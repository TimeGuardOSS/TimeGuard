namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Изолированный доступ к перечислению сессий Windows и учётным записям их пользователей.
/// Позволяет тестировать <see cref="WindowsUserSessionProvider"/> без Windows API.
/// </summary>
internal interface IWindowsSessionApi
{
    IReadOnlyList<RawWindowsSession> EnumerateSessions();

    WindowsSessionAccount? TryGetAccount(int sessionId);
}
