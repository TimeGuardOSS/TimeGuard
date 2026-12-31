namespace TimeGuard.Agent;

/// <summary>Чистое правило определения роли сессии по правам администратора.</summary>
public static class SessionRolePolicy
{
    public static AgentSessionRole Resolve(bool isAdministrator) =>
        isAdministrator ? AgentSessionRole.ParentAdministrator : AgentSessionRole.Child;
}
