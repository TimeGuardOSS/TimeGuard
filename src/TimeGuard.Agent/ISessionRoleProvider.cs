namespace TimeGuard.Agent;

/// <summary>
/// Определение текущей сессии и прав пользователя (ребёнок или родитель-администратор).
/// Windows-реализация находится в Interop; в тестах подменяется fake-провайдером.
/// </summary>
public interface ISessionRoleProvider
{
    AgentSessionInfo GetCurrentSession();
}
