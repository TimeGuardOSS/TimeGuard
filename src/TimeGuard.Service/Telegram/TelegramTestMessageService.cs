using Microsoft.Extensions.Logging;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Отправка проверочного сообщения в привязанный родительский чат Telegram.
/// Использует только проверенный токен и привязанный чат из
/// <see cref="TelegramBotService"/>; токен не покидает службу и редактируется в ошибках.
/// </summary>
public sealed class TelegramTestMessageService
{
    private const string TestMessageHtml =
        "✅ <b>TimeGuard на связи</b>\n\n" +
        "Это тестовое сообщение из приложения TimeGuard. Бот готов присылать заявки " +
        "ребёнка на дополнительное время и уведомления в этот чат.\n\n" +
        "Список команд — /help.";

    private readonly TelegramBotService _botService;
    private readonly ITelegramBotClient _client;
    private readonly ILogger<TelegramTestMessageService> _logger;

    public TelegramTestMessageService(
        TelegramBotService botService,
        ITelegramBotClient client,
        ILogger<TelegramTestMessageService> logger)
    {
        _botService = botService ?? throw new ArgumentNullException(nameof(botService));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task SendAsync(CancellationToken cancellationToken = default)
    {
        var targets = _botService.GetNotificationTargets();
        if (targets.Count == 0)
        {
            throw new InvalidOperationException(
                "Тестовое сообщение можно отправить после успешной проверки токена и привязки чата.");
        }

        var delivered = 0;
        Exception? lastFailure = null;
        foreach (var target in targets)
        {
            try
            {
                await _client.SendMessageAsync(
                        target.Token,
                        target.ChatId,
                        TestMessageHtml,
                        inlineKeyboard: null,
                        parseMode: TelegramParseMode.Html,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                delivered++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (TelegramBotApiException ex)
            {
                var message = TelegramSecretRedactor.Redact(ex.Description, target.Token);
                var description = string.IsNullOrWhiteSpace(message)
                    ? "Не удалось отправить сообщение в Telegram."
                    : message;
                lastFailure = new TelegramBotApiException(ex.Method, ex.ErrorCode, description);
                _logger.LogWarning(
                    "Не удалось отправить тестовое сообщение Telegram: {Reason}",
                    description);
            }
            catch (Exception ex)
            {
                var message = TelegramSecretRedactor.Redact(ex.Message, target.Token);
                var description = string.IsNullOrWhiteSpace(message)
                    ? "Не удалось отправить сообщение в Telegram."
                    : message;
                lastFailure = new TelegramBotApiException("sendMessage", null, description);
                _logger.LogWarning(
                    "Не удалось отправить тестовое сообщение Telegram: {Reason}",
                    description);
            }
        }

        if (delivered == 0 && lastFailure is not null)
        {
            throw lastFailure;
        }

        _logger.LogInformation(
            "Тестовое сообщение Telegram отправлено в чатов: {Delivered}.",
            delivered);
    }
}
