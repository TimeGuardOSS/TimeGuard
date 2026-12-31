namespace TimeGuard.Core;

/// <summary>
/// Правило определения сессии ребёнка: только интерактивная сессия обычного
/// (не администратора) пользователя. Сессия 0 (службы) и администраторы игнорируются.
/// </summary>
public static class MonitoredSessionPolicy
{
    public static bool IsMonitored(UserSessionInfo? session)
    {
        if (session is null)
        {
            return false;
        }

        return session.SessionId > 0
               && session.IsInteractive
               && !session.IsAdministrator
               && !string.IsNullOrWhiteSpace(session.UserName);
    }

    /// <summary>Возвращает множество ID сессий, которые нужно отслеживать.</summary>
    public static IReadOnlySet<int> GetMonitoredSessionIds(IEnumerable<UserSessionInfo> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        var result = new HashSet<int>();
        foreach (var session in sessions)
        {
            if (IsMonitored(session))
            {
                result.Add(session.SessionId);
            }
        }

        return result;
    }
}
