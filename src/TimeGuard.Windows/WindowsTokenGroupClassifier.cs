namespace TimeGuard.Windows;

/// <summary>
/// Классификация токена по нативным группам. Не вызывает Windows API и
/// поэтому тестируется на Linux.
/// </summary>
internal static class WindowsTokenGroupClassifier
{
    internal const string BuiltinAdministratorsSid = "S-1-5-32-544";
    internal const string LocalSystemSid = "S-1-5-18";

    /// <summary>
    /// Возвращает true, если в токене есть группа Administrators (с любыми
    /// атрибутами, включая deny-only у фильтрованного токена UAC) или LocalSystem,
    /// либо если токен является ограниченным токеном UAC (Limited): такой токен
    /// Windows создаёт только для членов группы администраторов.
    /// </summary>
    public static bool IsAdministrator(
        IEnumerable<WindowsTokenGroup>? groups,
        bool isLimitedElevation = false)
    {
        if (isLimitedElevation)
        {
            return true;
        }

        if (groups is null)
        {
            return false;
        }

        foreach (var group in groups)
        {
            if (string.Equals(group.Sid, BuiltinAdministratorsSid, StringComparison.OrdinalIgnoreCase)
                || string.Equals(group.Sid, LocalSystemSid, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
