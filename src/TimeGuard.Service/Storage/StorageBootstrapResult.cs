using TimeGuard.Core;
using TimeGuard.Service.Security;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Storage;

/// <summary>Результат инициализации хранилища при старте службы.</summary>
public sealed record StorageBootstrapResult(
    StorageLoadResult<TimeGuardSettings> Settings,
    StorageLoadResult<TimeGuardState> State,
    StorageLoadResult<PinData> Pin,
    StorageLoadResult<TelegramSettings> TelegramSettings,
    StorageLoadResult<ExtraTimeRequestsData> ExtraTimeRequests,
    StorageLoadResult<TelegramNotificationState> TelegramNotificationState,
    StorageLoadResult<UpdateState> UpdateState);
