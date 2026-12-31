using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent;

/// <summary>
/// Обёртка IPC-команд службы для агента: телеметрия, полный и облегчённый статус, добавление времени,
/// проверка PIN, изменение настроек, статистика и список приложений.
/// Возвращает ответы службы без подмены кодов ошибок; транспорт подменяется в тестах.
/// </summary>
public interface IAgentServiceClient
{
    Task<IpcResponse> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<IpcResponse> GetStatusSummaryAsync(CancellationToken cancellationToken = default);

    Task<IpcResponse> SendTelemetryAsync(
        AgentTelemetryRequest request,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> GrantExtraTimeAsync(
        int minutes = GrantExtraTimeRequest.DefaultMinutes,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> GrantBonusDayAsync(
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> GrantControlPauseAsync(
        int minutes = GrantControlPauseRequest.DefaultMinutes,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> CancelControlOverrideAsync(
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> VerifyPinAsync(
        string? pin,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> SetLimitAsync(
        DayOfWeek day,
        int minutes,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> SetResetHourAsync(
        int resetHour,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> AddRuleAsync(
        string? path,
        string? sha256,
        AppStatus status,
        ChildInheritanceMode childInheritance = ChildInheritanceMode.None,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> RemoveRuleAsync(
        string? path,
        string? sha256,
        AppStatus? status = null,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> SetWarningThresholdsAsync(
        IReadOnlyList<int> minutes,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> SetPinAsync(
        string? currentPin,
        string newPin,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> GetStatisticsAsync(
        int days = UsageStatistics.DefaultDays,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> GetApplicationsAsync(CancellationToken cancellationToken = default);

    Task<IpcResponse> GetTelegramSettingsAsync(
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> SetTelegramTokenAsync(
        string token,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> RemoveTelegramTokenAsync(
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> CreateTelegramPairingCodeAsync(
        TelegramChatRole role = TelegramChatRole.Parent,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> UnlinkTelegramChatAsync(
        string? linkId = null,
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> SetTelegramNotificationSettingsAsync(
        SetTelegramNotificationSettingsRequest request,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> SendTelegramTestMessageAsync(
        string? pin = null,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> RequestExtraTimeApprovalAsync(
        int minutes = ExtraTimeRequestRules.DefaultMinutes,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> GetExtraTimeApprovalStatusAsync(
        string requestId,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> CancelExtraTimeApprovalAsync(
        string requestId,
        CancellationToken cancellationToken = default);

    Task<IpcResponse> GetUpdateStatusAsync(CancellationToken cancellationToken = default);

    Task<IpcResponse> CheckForUpdatesAsync(CancellationToken cancellationToken = default);

    Task<IpcResponse> SetUpdateAutoCheckAsync(
        bool enabled,
        CancellationToken cancellationToken = default);
}
