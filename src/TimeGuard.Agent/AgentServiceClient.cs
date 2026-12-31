using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent;

/// <summary>
/// Преобразует вызовы агента в IPC-запросы службы. Не содержит бизнес-правил:
/// проверку PIN, прав и настроек выполняет служба, а окно агента показывает её ответ.
/// </summary>
public sealed class AgentServiceClient : IAgentServiceClient
{
    private readonly IAgentServiceTransport _transport;

    public AgentServiceClient(IAgentServiceTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    public Task<IpcResponse> GetStatusAsync(CancellationToken cancellationToken = default) =>
        SendAsync(new StatusRequest(), cancellationToken);

    public Task<IpcResponse> GetStatusSummaryAsync(CancellationToken cancellationToken = default) =>
        SendAsync(new StatusSummaryRequest(), cancellationToken);

    public Task<IpcResponse> SendTelemetryAsync(
        AgentTelemetryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync(request, cancellationToken);
    }

    public Task<IpcResponse> GrantExtraTimeAsync(
        int minutes = GrantExtraTimeRequest.DefaultMinutes,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new GrantExtraTimeRequest { Minutes = minutes, Pin = pin },
            cancellationToken);

    public Task<IpcResponse> GrantBonusDayAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(new GrantBonusDayRequest { Pin = pin }, cancellationToken);

    public Task<IpcResponse> GrantControlPauseAsync(
        int minutes = GrantControlPauseRequest.DefaultMinutes,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new GrantControlPauseRequest { Minutes = minutes, Pin = pin },
            cancellationToken);

    public Task<IpcResponse> CancelControlOverrideAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(new CancelControlOverrideRequest { Pin = pin }, cancellationToken);

    public Task<IpcResponse> VerifyPinAsync(
        string? pin,
        CancellationToken cancellationToken = default) =>
        SendAsync(new VerifyPinRequest { Pin = pin }, cancellationToken);

    public Task<IpcResponse> SetLimitAsync(
        DayOfWeek day,
        int minutes,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new SetLimitRequest
            {
                Day = day,
                Minutes = minutes,
                Pin = pin,
            },
            cancellationToken);

    public Task<IpcResponse> SetResetHourAsync(
        int resetHour,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new SetResetHourRequest { ResetHour = resetHour, Pin = pin },
            cancellationToken);

    public Task<IpcResponse> AddRuleAsync(
        string? path,
        string? sha256,
        AppStatus status,
        ChildInheritanceMode childInheritance = ChildInheritanceMode.None,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new AddRuleRequest
            {
                Path = path,
                Sha256 = sha256,
                Status = status,
                ChildInheritance = childInheritance,
                Pin = pin,
            },
            cancellationToken);

    public Task<IpcResponse> RemoveRuleAsync(
        string? path,
        string? sha256,
        AppStatus? status = null,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new RemoveRuleRequest
            {
                Path = path,
                Sha256 = sha256,
                Status = status,
                Pin = pin,
            },
            cancellationToken);

    public Task<IpcResponse> SetWarningThresholdsAsync(
        IReadOnlyList<int> minutes,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(minutes);
        return SendAsync(
            new SetWarningThresholdsRequest
            {
                Minutes = [.. minutes],
                Pin = pin,
            },
            cancellationToken);
    }

    public Task<IpcResponse> SetPinAsync(
        string? currentPin,
        string newPin,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new SetPinRequest { CurrentPin = currentPin, NewPin = newPin },
            cancellationToken);

    public Task<IpcResponse> GetStatisticsAsync(
        int days = UsageStatistics.DefaultDays,
        CancellationToken cancellationToken = default) =>
        SendAsync(new StatisticsRequest { Days = days }, cancellationToken);

    public Task<IpcResponse> GetApplicationsAsync(CancellationToken cancellationToken = default) =>
        SendAsync(new ApplicationsRequest(), cancellationToken);

    public Task<IpcResponse> GetTelegramSettingsAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(new TelegramSettingsRequest { Pin = pin }, cancellationToken);

    public Task<IpcResponse> SetTelegramTokenAsync(
        string token,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new SetTelegramTokenRequest { Token = token, Pin = pin },
            cancellationToken);

    public Task<IpcResponse> RemoveTelegramTokenAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(new RemoveTelegramTokenRequest { Pin = pin }, cancellationToken);

    public Task<IpcResponse> CreateTelegramPairingCodeAsync(
        TelegramChatRole role = TelegramChatRole.Parent,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(new CreateTelegramPairingCodeRequest { Role = role, Pin = pin }, cancellationToken);

    public Task<IpcResponse> UnlinkTelegramChatAsync(
        string? linkId = null,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(new UnlinkTelegramChatRequest { LinkId = linkId, Pin = pin }, cancellationToken);

    public Task<IpcResponse> SetTelegramNotificationSettingsAsync(
        SetTelegramNotificationSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync(request, cancellationToken);
    }

    public Task<IpcResponse> SendTelegramTestMessageAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(new SendTelegramTestMessageRequest { Pin = pin }, cancellationToken);

    public Task<IpcResponse> RequestExtraTimeApprovalAsync(
        int minutes = ExtraTimeRequestRules.DefaultMinutes,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new RequestExtraTimeApprovalRequest { Minutes = minutes },
            cancellationToken);

    public Task<IpcResponse> GetExtraTimeApprovalStatusAsync(
        string requestId,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new ExtraTimeApprovalStatusRequest { RequestId = requestId },
            cancellationToken);

    public Task<IpcResponse> CancelExtraTimeApprovalAsync(
        string requestId,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new CancelExtraTimeApprovalRequest { RequestId = requestId },
            cancellationToken);

    public Task<IpcResponse> GetUpdateStatusAsync(CancellationToken cancellationToken = default) =>
        SendAsync(new UpdateStatusRequest(), cancellationToken);

    public Task<IpcResponse> CheckForUpdatesAsync(CancellationToken cancellationToken = default) =>
        SendAsync(new CheckForUpdatesRequest(), cancellationToken);

    public Task<IpcResponse> SetUpdateAutoCheckAsync(
        bool enabled,
        CancellationToken cancellationToken = default) =>
        SendAsync(new SetUpdateAutoCheckRequest { Enabled = enabled }, cancellationToken);

    private Task<IpcResponse> SendAsync(IpcRequest request, CancellationToken cancellationToken) =>
        _transport.SendAsync(request, cancellationToken);
}
