using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Источник сведений о сессиях Windows и вошедших в них пользователях.
/// Реализация для Windows изолирована в <see cref="WindowsUserSessionProvider"/>;
/// в тестах подменяется без вызовов Windows API.
/// </summary>
public interface IUserSessionProvider
{
    IReadOnlyList<UserSessionInfo> GetSessions();
}
