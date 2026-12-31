using System.Runtime.Versioning;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// Определяет роль текущей сессии Windows: ребёнок или родитель-администратор.
/// Если учётную запись или права определить не удалось, консервативно выбирается
/// роль ребёнка (настройки потребуют PIN). Требует проверки на Windows VM под
/// обычным пользователем и администратором (включая фильтрованный токен UAC).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSessionRoleProvider : ISessionRoleProvider
{
    private readonly IWindowsSessionRoleApi _api;

    public WindowsSessionRoleProvider()
        : this(new WindowsSessionRoleApi())
    {
    }

    internal WindowsSessionRoleProvider(IWindowsSessionRoleApi api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public AgentSessionInfo GetCurrentSession()
    {
        var sessionId = _api.GetCurrentSessionId() ?? 0;
        var account = _api.GetCurrentAccount();
        if (account is null)
        {
            return new AgentSessionInfo(sessionId, string.Empty, null, IsAdministrator: false);
        }

        return new AgentSessionInfo(
            sessionId,
            account.UserName,
            account.Sid,
            account.IsAdministrator);
    }
}
