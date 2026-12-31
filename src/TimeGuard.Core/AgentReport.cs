namespace TimeGuard.Core;

/// <summary>
/// Последний отчёт агента о состоянии сессии. Время получения фиксирует служба,
/// чтобы таймаут 15 секунд не зависел от часов клиента.
/// </summary>
public sealed record AgentReport(
    int SessionId,
    string? ForegroundPath,
    string? ForegroundSha256,
    bool ScreenLocked,
    DateTimeOffset ReceivedAt,
    int? ForegroundProcessId = null);
