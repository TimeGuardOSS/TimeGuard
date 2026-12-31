using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Runtime;
using TimeGuard.Service.Security;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Hosting;

/// <summary>
/// Жизненный цикл службы: при старте инициализирует постоянное хранилище, слой
/// применённых настроек и рантайм-состояние, пишет сводку в лог и удерживает процесс
/// запущенным. При остановке сохраняет несохранённый расход времени в state.json.
/// </summary>
internal sealed class ServiceRuntime : BackgroundService
{
    private readonly ILogger<ServiceRuntime> _logger;
    private readonly TimeGuardPaths _paths;
    private readonly StorageBootstrapper _storageBootstrapper;
    private readonly ISettingsService _settingsService;
    private readonly IPinService _pinService;
    private readonly RuntimeState _runtimeState;
    private readonly ITelegramBotService _telegramBotService;
    private readonly TelegramNotificationService _telegramNotificationService;
    private readonly UpdateCheckService _updateCheckService;

    public ServiceRuntime(
        ILogger<ServiceRuntime> logger,
        TimeGuardPaths paths,
        StorageBootstrapper storageBootstrapper,
        ISettingsService settingsService,
        IPinService pinService,
        RuntimeState runtimeState,
        ITelegramBotService telegramBotService,
        TelegramNotificationService telegramNotificationService,
        UpdateCheckService updateCheckService)
    {
        _logger = logger;
        _paths = paths;
        _storageBootstrapper = storageBootstrapper;
        _settingsService = settingsService;
        _pinService = pinService;
        _runtimeState = runtimeState;
        _telegramBotService = telegramBotService;
        _telegramNotificationService = telegramNotificationService;
        _updateCheckService = updateCheckService
                              ?? throw new ArgumentNullException(nameof(updateCheckService));
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Служба {ServiceName} запускается. Каталог данных: {DataDirectory}.",
            ServiceMetadata.ServiceName,
            _paths.DataDirectory);

        StorageBootstrapResult storage;
        try
        {
            storage = _storageBootstrapper.Initialize();
        }
        catch (Exception ex)
        {
            _logger.LogCritical(
                ex,
                "Не удалось инициализировать хранилище в каталоге {DataDirectory}.",
                _paths.DataDirectory);
            throw;
        }

        // Хранилище уже проверено и загружено; слои выше получают независимые копии.
        _settingsService.Initialize(storage.Settings.Value);
        _pinService.Initialize(storage.Pin.Value);
        _runtimeState.Initialize(storage.Settings.Value, storage.State.Value);
        _telegramBotService.Initialize(
            storage.TelegramSettings.Value,
            storage.ExtraTimeRequests.Value);
        _telegramNotificationService.Initialize(storage.TelegramNotificationState.Value);
        _updateCheckService.Initialize(storage.UpdateState.Value);

        LogStorageSummary(storage);

        await base.StartAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Служба {ServiceName} запущена.", ServiceMetadata.ServiceName);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Штатная остановка по сигналу хоста.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Служба {ServiceName} останавливается.", ServiceMetadata.ServiceName);

        try
        {
            await base.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            FlushPendingState();
            _logger.LogInformation("Служба {ServiceName} остановлена.", ServiceMetadata.ServiceName);
        }
    }

    private void FlushPendingState()
    {
        try
        {
            if (_runtimeState.SaveIfDirty())
            {
                _logger.LogInformation(
                    "Несохранённое состояние учёта сохранено в state.json при остановке службы.");
            }
        }
        catch (Exception ex)
        {
            // Остановка службы важнее ошибки записи: изменения остаются в памяти до
            // завершения процесса, а ошибка фиксируется в логе.
            _logger.LogError(
                ex,
                "Не удалось сохранить состояние учёта в state.json при остановке службы.");
        }
    }

    private void LogStorageSummary(StorageBootstrapResult storage)
    {
        var settings = storage.Settings.Value;
        var state = storage.State.Value;

        var telegram = storage.TelegramSettings.Value;
        var telegramState = telegram.Token is null
            ? "токен не задан"
            : telegram.LinkedChatCount == 0
                ? "токен задан, чаты не привязаны"
                : "бот настроен, чатов привязано: " + telegram.LinkedChatCount.ToString();

        _logger.LogInformation(
            "Хранилище инициализировано: настройки {SettingsOrigin} (правил: {RuleCount}, " +
            "сброс в {ResetHour:00}:00, SystemRoot: {SystemRoot}); состояние {StateOrigin} " +
            "(логический день: {LogicalDay}, израсходовано мс: {SpentMs}, приложений: {AppCount}); " +
            "PIN: {PinState}; Telegram: {TelegramState}; заявок в хранилище: {RequestCount}.",
            storage.Settings.WasRecovered
                ? "восстановлены по умолчанию после ошибки"
                : storage.Settings.WasCreated
                    ? "созданы по умолчанию"
                    : "загружены с диска",
            settings.AppRules.Count,
            settings.ResetHour,
            settings.SystemRoot,
            storage.State.WasRecovered
                ? "восстановлено по умолчанию после ошибки"
                : storage.State.WasCreated
                    ? "создано по умолчанию"
                    : "загружено с диска",
            string.IsNullOrEmpty(state.LogicalDay) ? "не инициализирован" : state.LogicalDay,
            state.SpentMs,
            state.SpentByAppMs.Count,
            storage.Pin.Value.Pin is null ? "не задан" : "задан",
            telegramState,
            storage.ExtraTimeRequests.Value.Requests.Count);
    }
}
