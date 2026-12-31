using TimeGuard.Windows;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Изолированный доступ к состоянию блокировки сессии Windows.
/// Позволяет тестировать <see cref="WindowsScreenLockProvider"/> без Windows API.
/// </summary>
internal interface IWindowsSessionLockApi
{
    /// <summary>Состояние сессии или null, если запросить его не удалось.</summary>
    WindowsSessionLockState? Query(int sessionId);
}
