namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Итог мягкого закрытия окон процесса: сколько окон найдено, сколько WM_CLOSE отправлено,
/// сколько ошибок и был ли запущен помощник закрытия в пользовательской сессии.
/// </summary>
public sealed record WindowCloseResult(
    int WindowsMatched,
    int MessagesPosted,
    int Failed,
    bool HelperStarted = false)
{
    public static WindowCloseResult Empty { get; } = new(0, 0, 0);

    public bool HasFailures => Failed > 0;
}
