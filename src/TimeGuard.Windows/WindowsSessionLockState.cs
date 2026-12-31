namespace TimeGuard.Windows;

/// <summary>Состояние сессии и флаг блокировки из WTSSessionInfoEx.</summary>
internal readonly record struct WindowsSessionLockState(
    int SessionState,
    int SessionFlags);
