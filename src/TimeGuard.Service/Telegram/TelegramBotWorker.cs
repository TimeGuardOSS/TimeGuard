using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Logging;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Фоновая служба Telegram-бота: без токена простаивает, при сохранении токена
/// асинхронно проверяет его через getMe и затем выполняет long polling getUpdates.
/// Обрабатывает привязку родительского чата по одноразовому коду. При сетевых
/// ошибках использует экспоненциальный backoff 1→60 с; повторяющиеся ошибки не
/// засоряют журнал. При смене или удалении токена текущий цикл немедленно отменяется.
/// </summary>
internal sealed class TelegramBotWorker : BackgroundService
{
    private readonly TelegramBotService _service;
    private readonly ITelegramBotClient _client;
    private readonly TelegramOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TelegramBotWorker> _logger;
    private readonly TelegramUpdateDispatcher _updateDispatcher;
    private readonly LogThrottle _logThrottle;

    public TelegramBotWorker(
        TelegramBotService service,
        ITelegramBotClient client,
        TelegramOptions options,
        TimeProvider timeProvider,
        ILogger<TelegramBotWorker> logger,
        IExtraTimeRequestService? requestService = null,
        TelegramBotCommandService? commandService = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _updateDispatcher = new TelegramUpdateDispatcher(service, client, requestService, commandService, logger);

        _options.Validate();
        _logThrottle = new LogThrottle(timeProvider: timeProvider);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Telegram-бот запущен.");

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var work = _service.GetWorkState();
                if (work.Token is null)
                {
                    if (!await WaitForTokenChangeAsync(work.Revision, stoppingToken).ConfigureAwait(false))
                    {
                        break;
                    }

                    continue;
                }

                var continuePolling = false;
                using (var tokenStopping = CancellationTokenSource.CreateLinkedTokenSource(
                           stoppingToken,
                           work.TokenChanged))
                {
                    try
                    {
                        continuePolling = await RunTokenAsync(work.Token, tokenStopping.Token)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (tokenStopping.IsCancellationRequested)
                    {
                        continuePolling = false;
                    }
                    catch (Exception ex)
                    {
                        var message = TelegramSecretRedactor.Redact(ex.Message, work.Token);
                        _service.ReportError(work.Token, "Ошибка цикла Telegram-бота.");
                        LogThrottled(
                            "worker-cycle",
                            LogLevel.Warning,
                            $"Ошибка цикла Telegram-бота: {message}");
                        continuePolling = false;
                    }
                }

                if (!continuePolling
                    && !await WaitForTokenChangeAsync(work.Revision, stoppingToken).ConfigureAwait(false))
                {
                    break;
                }
            }
        }
        finally
        {
            _logger.LogInformation("Telegram-бот остановлен.");
        }
    }

    internal TimeSpan GetBackoffDelay(int failures)
    {
        var exponent = Math.Clamp(failures, 0, 30);
        var ticks = _options.ErrorBackoff.Ticks * Math.Pow(2, exponent);
        if (ticks >= _options.MaxErrorBackoff.Ticks)
        {
            return _options.MaxErrorBackoff;
        }

        return TimeSpan.FromTicks((long)ticks);
    }

    private async Task ConfigureBotProfileAsync(string token, CancellationToken cancellationToken)
    {
        await TryConfigureBotProfileStepAsync(
                token,
                "меню команд",
                () => _client.SetMyCommandsAsync(token, TelegramBotProfile.Commands, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
        await TryConfigureBotProfileStepAsync(
                token,
                "описание",
                () => _client.SetMyDescriptionAsync(token, TelegramBotProfile.Description, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
        await TryConfigureBotProfileStepAsync(
                token,
                "короткое описание",
                () => _client.SetMyShortDescriptionAsync(token, TelegramBotProfile.ShortDescription, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task TryConfigureBotProfileStepAsync(
        string token,
        string step,
        Func<Task> action,
        CancellationToken cancellationToken)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var message = TelegramSecretRedactor.Redact(ex.Message, token);
            LogThrottled(
                "profile-setup",
                LogLevel.Warning,
                $"Не удалось обновить {step} Telegram-бота: {message}");
        }
    }

    private async Task<bool> RunTokenAsync(string token, CancellationToken tokenStopping)
    {
        var validationFailures = 0;
        while (!tokenStopping.IsCancellationRequested)
        {
            try
            {
                var info = await _client.GetMeAsync(token, tokenStopping).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(info.Username)
                    || !TelegramToken.IsValidUsername(info.Username))
                {
                    _service.ReportError(token, "Telegram вернул некорректное имя бота.");
                    LogThrottled(
                        "token-invalid",
                        LogLevel.Warning,
                        "Проверка токена Telegram-бота не удалась: Telegram вернул некорректное имя бота.");
                    return false;
                }

                if (tokenStopping.IsCancellationRequested)
                {
                    return false;
                }

                await ConfigureBotProfileAsync(token, tokenStopping).ConfigureAwait(false);
                if (!_service.ReportTokenValid(token, info.Username))
                {
                    return false;
                }

                _logger.LogInformation(
                    "Токен Telegram-бота проверен: @{BotUsername}.",
                    info.Username);
                break;
            }
            catch (OperationCanceledException) when (tokenStopping.IsCancellationRequested)
            {
                return false;
            }
            catch (TelegramBotApiException ex) when (ex.IsUnauthorized)
            {
                _service.ReportError(token, "Telegram отклонил токен бота.");
                LogThrottled(
                    "token-unauthorized",
                    LogLevel.Warning,
                    "Проверка токена Telegram-бота не удалась: Telegram отклонил токен.");
                return false;
            }
            catch (TelegramBotApiException ex)
            {
                var message = TelegramSecretRedactor.Redact(ex.Message, token);
                _service.ReportError(token, message);
                LogThrottled(
                    "token-network",
                    LogLevel.Warning,
                    $"Не удалось проверить токен Telegram-бота: {message}");
                if (!await DelayBackoffAsync(validationFailures++, tokenStopping).ConfigureAwait(false))
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                var message = TelegramSecretRedactor.Redact(ex.Message, token);
                _service.ReportError(token, "Ошибка проверки токена Telegram-бота.");
                LogThrottled(
                    "token-unexpected",
                    LogLevel.Warning,
                    $"Ошибка проверки токена Telegram-бота: {message}");
                if (!await DelayBackoffAsync(validationFailures++, tokenStopping).ConfigureAwait(false))
                {
                    return false;
                }
            }
        }

        if (tokenStopping.IsCancellationRequested)
        {
            return false;
        }

        long offset = 0;
        var pollFailures = 0;
        var timeoutSeconds = Math.Clamp(
            (int)_options.LongPollTimeout.TotalSeconds,
            0,
            60);
        while (!tokenStopping.IsCancellationRequested)
        {
            IReadOnlyList<TelegramUpdate> updates;
            try
            {
                updates = await _client
                    .GetUpdatesAsync(token, offset, timeoutSeconds, tokenStopping)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (tokenStopping.IsCancellationRequested)
            {
                return false;
            }
            catch (TelegramBotApiException ex) when (ex.IsUnauthorized)
            {
                _service.ReportPollingError(token, "Telegram отклонил токен бота.");
                LogThrottled(
                    "poll-unauthorized",
                    LogLevel.Warning,
                    "Long polling Telegram остановлен: Telegram отклонил токен.");
                return false;
            }
            catch (TelegramBotApiException ex)
            {
                var message = TelegramSecretRedactor.Redact(ex.Message, token);
                _service.ReportPollingError(token, message);
                LogThrottled(
                    "poll-error",
                    LogLevel.Warning,
                    $"Ошибка long polling Telegram: {message}");
                if (!await DelayBackoffAsync(pollFailures++, tokenStopping).ConfigureAwait(false))
                {
                    return false;
                }

                continue;
            }
            catch (Exception ex)
            {
                var message = TelegramSecretRedactor.Redact(ex.Message, token);
                _service.ReportPollingError(token, "Ошибка long polling Telegram.");
                LogThrottled(
                    "poll-unexpected",
                    LogLevel.Warning,
                    $"Ошибка long polling Telegram: {message}");
                if (!await DelayBackoffAsync(pollFailures++, tokenStopping).ConfigureAwait(false))
                {
                    return false;
                }

                continue;
            }

            if (tokenStopping.IsCancellationRequested)
            {
                return false;
            }

            pollFailures = 0;
            _service.ReportPollingRecovered(token);

            if (updates is null)
            {
                continue;
            }

            foreach (var update in updates)
            {
                if (tokenStopping.IsCancellationRequested)
                {
                    return false;
                }

                if (update is null)
                {
                    continue;
                }

                if (update.UpdateId >= offset)
                {
                    offset = update.UpdateId + 1;
                }

                try
                {
                    await _updateDispatcher.DispatchAsync(token, update, tokenStopping).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (tokenStopping.IsCancellationRequested)
                {
                    return false;
                }
                catch (Exception ex)
                {
                    var message = TelegramSecretRedactor.Redact(ex.Message, token);
                    LogThrottled(
                        "update-error",
                        LogLevel.Warning,
                        $"Не удалось обработать обновление Telegram: {message}");
                }
            }
        }

        return false;
    }

    private async Task<bool> DelayBackoffAsync(int failures, CancellationToken cancellationToken)
    {
        var delay = GetBackoffDelay(failures);
        try
        {
            await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task<bool> WaitForTokenChangeAsync(long revision, CancellationToken stoppingToken)
    {
        try
        {
            await _service.WaitForTokenChangeAsync(revision, stoppingToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private void LogThrottled(string key, LogLevel level, string message)
    {
        if (!_logThrottle.ShouldLog(key))
        {
            return;
        }

        _logger.Log(level, "{Message}", message);
    }
}
