using System.Runtime.Versioning;
using System.Security.Principal;

namespace TimeGuard.Windows;

/// <summary>
/// Проверка членства пользовательского токена Windows в группе администраторов.
/// Учитывает фильтрованный токен UAC: читает нативные группы токена (где
/// Administrators остаётся с атрибутом deny-only 0x10) и тип повышения прав.
/// Требует проверки на Windows VM (в том числе работа из-под LocalSystem).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsTokenInspector
{
    public static bool IsAdministrator(WindowsIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);

        // Быстрая проверка без P/Invoke: для полного токена администратора и
        // обычных пользовательских токенов WindowsPrincipal даёт верный ответ.
        var principal = new WindowsPrincipal(identity);
        if (principal.IsInRole(WindowsBuiltInRole.Administrator))
        {
            return true;
        }

        var token = identity.Token;
        var isLimitedElevation = false;
        if (token != IntPtr.Zero)
        {
            isLimitedElevation = WindowsTokenGroupReader.IsLimitedElevation(token);
            if (WindowsTokenGroupReader.TryGetGroups(token, out var groups)
                && WindowsTokenGroupClassifier.IsAdministrator(groups, isLimitedElevation))
            {
                return true;
            }
        }

        // Ограниченный токен UAC однозначно принадлежит администратору, даже если
        // нативные группы по какой-то причине прочитать не удалось.
        if (isLimitedElevation)
        {
            return true;
        }

        // Резервная проверка по управляемому представлению групп токена.
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        foreach (var group in identity.Groups ?? [])
        {
            if (group.Equals(administrators) || group.Equals(system))
            {
                return true;
            }
        }

        return false;
    }
}
