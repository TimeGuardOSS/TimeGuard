namespace TimeGuard.Core;

/// <summary>Процесс, который нужно закрыть, и причина закрытия.</summary>
public sealed record EnforcementTarget(
    RunningProcess Process,
    AppStatus Status,
    EnforcementReason Reason);
