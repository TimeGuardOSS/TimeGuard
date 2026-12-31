using TimeGuard.Windows;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// Изолированный доступ к текущей сессии и состоянию её блокировки.
/// Позволяет проверять <see cref="WindowsScreenLockSource"/> без Windows API.
/// </summary>
internal interface IWindowsSessionLockApi
{
    /// <summary>ID текущей сессии Windows или null, если его не удалось определить.</summary>
    int? GetCurrentSessionId();

    /// <summary>Состояние сессии или null, если запросить его не удалось.</summary>
    WindowsSessionLockState? Query(int sessionId);
}
