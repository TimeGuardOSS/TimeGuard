namespace TimeGuard.Core;

/// <summary>
/// Решение по учёту времени на один тик. Для <see cref="UsageTickAction.Consume"/>
/// заполнены путь и статус учитываемого приложения; для <see cref="UsageTickAction.Enforce"/> —
/// путь и статус запрещённого приложения.
/// </summary>
public sealed record UsageTickPlan(
    UsageTickAction Action,
    UsagePauseReason PauseReason,
    string? AppPath,
    string? AppSha256,
    AppStatus? AppStatus);
