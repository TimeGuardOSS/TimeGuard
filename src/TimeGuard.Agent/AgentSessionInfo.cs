namespace TimeGuard.Agent;

/// <summary>Сведения о текущей сессии и пользователе, определённые Interop-слоем.</summary>
public sealed record AgentSessionInfo(
    int SessionId,
    string UserName,
    string? Sid,
    bool IsAdministrator)
{
    public AgentSessionRole Role => SessionRolePolicy.Resolve(IsAdministrator);
}
