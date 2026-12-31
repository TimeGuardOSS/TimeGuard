using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent;

/// <summary>
/// Результат опроса статуса службы. Сработавшие предупреждения возвращаются только
/// при успешном снимке статуса; ошибки не роняют цикл агента.
/// </summary>
public sealed record AgentStatusPollResult(
    bool Attempted,
    IpcResponse? Response,
    IpcStatusSummarySnapshot? Status,
    IReadOnlyList<UsageWarning> Warnings,
    Exception? Error)
{
    public bool Succeeded =>
        Response is { Success: true } && Status is not null && Error is null;
}
