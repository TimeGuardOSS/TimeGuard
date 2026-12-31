namespace TimeGuard.Service.Agents;

/// <summary>
/// Запуск процесса агента в интерактивной сессии пользователя. Windows-реализация
/// использует токен сессии и <c>CreateProcessAsUser</c>; в тестах подменяется без
/// вызовов Windows API.
/// </summary>
public interface IAgentProcessLauncher
{
    bool TryLaunch(int sessionId, string executablePath, out int errorCode);
}
