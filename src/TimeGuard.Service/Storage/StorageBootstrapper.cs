using Microsoft.Extensions.Logging;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Storage;

/// <summary>
/// Инициализация хранилища при старте службы: создание каталога, ограничение прав,
/// создание файлов по умолчанию или загрузка существующих настроек, состояния,
/// PIN, настроек Telegram и заявок на дополнительное время. Повреждённые или
/// нечитаемые файлы заменяются значениями по умолчанию с резервной копией и
/// предупреждением в логе, не блокируя запуск службы.
/// </summary>
public sealed class StorageBootstrapper
{
    private readonly ISettingsStore _settingsStore;
    private readonly IStateStore _stateStore;
    private readonly IPinStore _pinStore;
    private readonly ITelegramSettingsStore _telegramSettingsStore;
    private readonly IExtraTimeRequestsStore _extraTimeRequestsStore;
    private readonly ITelegramNotificationStateStore _telegramNotificationStateStore;
    private readonly IUpdateStateStore _updateStateStore;
    private readonly IStorageAccessControl _accessControl;
    private readonly TimeGuardPaths _paths;
    private readonly ILogger<StorageBootstrapper> _logger;

    public StorageBootstrapper(
        ISettingsStore settingsStore,
        IStateStore stateStore,
        IPinStore pinStore,
        ITelegramSettingsStore telegramSettingsStore,
        IExtraTimeRequestsStore extraTimeRequestsStore,
        ITelegramNotificationStateStore telegramNotificationStateStore,
        IUpdateStateStore updateStateStore,
        IStorageAccessControl accessControl,
        TimeGuardPaths paths,
        ILogger<StorageBootstrapper> logger)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(stateStore);
        ArgumentNullException.ThrowIfNull(pinStore);
        ArgumentNullException.ThrowIfNull(telegramSettingsStore);
        ArgumentNullException.ThrowIfNull(extraTimeRequestsStore);
        ArgumentNullException.ThrowIfNull(telegramNotificationStateStore);
        ArgumentNullException.ThrowIfNull(updateStateStore);
        ArgumentNullException.ThrowIfNull(accessControl);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(logger);

        _settingsStore = settingsStore;
        _stateStore = stateStore;
        _pinStore = pinStore;
        _telegramSettingsStore = telegramSettingsStore;
        _extraTimeRequestsStore = extraTimeRequestsStore;
        _telegramNotificationStateStore = telegramNotificationStateStore;
        _updateStateStore = updateStateStore;
        _accessControl = accessControl;
        _paths = paths;
        _logger = logger;
    }

    public StorageBootstrapResult Initialize()
    {
        _accessControl.EnsureRestricted(_paths.DataDirectory);

        var settings = LogRecovery(
            _settingsStore.LoadOrCreate(),
            "восстановлены настройки по умолчанию");
        var state = LogRecovery(
            _stateStore.LoadOrCreate(),
            "состояние учёта сброшено");
        var pin = LogRecovery(
            _pinStore.LoadOrCreate(),
            "PIN сброшен; задайте новый PIN в настройках TimeGuard из сеанса администратора");
        var telegramSettings = LogRecovery(
            _telegramSettingsStore.LoadOrCreate(),
            "настройки Telegram-бота сброшены");
        var extraTimeRequests = LogRecovery(
            _extraTimeRequestsStore.LoadOrCreate(),
            "список заявок на дополнительное время сброшен");
        var telegramNotificationState = LogRecovery(
            _telegramNotificationStateStore.LoadOrCreate(),
            "состояние уведомлений Telegram сброшено");
        var updateState = LogRecovery(
            _updateStateStore.LoadOrCreate(),
            "update state reset to defaults");

        // Повторно ограничиваем права: файлы могли быть только что созданы.
        _accessControl.EnsureRestricted(_paths.DataDirectory);

        return new StorageBootstrapResult(
            settings,
            state,
            pin,
            telegramSettings,
            extraTimeRequests,
            telegramNotificationState,
            updateState);
    }

    private StorageLoadResult<T> LogRecovery<T>(StorageLoadResult<T> result, string consequence)
        where T : class
    {
        if (result.Recovery is not { } recovery)
        {
            return result;
        }

        var backup = recovery.BackupPath is null
            ? "резервную копию создать не удалось"
            : $"резервная копия сохранена в {recovery.BackupPath}";
        var persistence = recovery.DefaultPersisted
            ? "значение по умолчанию записано в файл"
            : recovery.PersistError is null
                ? "исходный файл не изменён, используется значение по умолчанию в памяти"
                : $"записать значение по умолчанию не удалось ({recovery.PersistError.Message}); " +
                  "используется значение по умолчанию в памяти";

        _logger.LogWarning(
            recovery.Error,
            "Файл {FilePath} не удалось загрузить или подготовить: {Reason}. {Consequence}; {Backup}; {Persistence}.",
            recovery.FilePath,
            recovery.Error.Message,
            consequence,
            backup,
            persistence);
        return result;
    }
}
