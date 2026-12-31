namespace TimeGuard.Agent.Interop;

/// <summary>
/// Изолированный доступ к текущей сессии Windows и учётной записи процесса.
/// Позволяет проверять <see cref="WindowsSessionRoleProvider"/> без Windows API.
/// </summary>
internal interface IWindowsSessionRoleApi
{
    /// <summary>ID текущей сессии Windows или null, если его не удалось определить.</summary>
    int? GetCurrentSessionId();

    /// <summary>Текущая учётная запись или null, если её не удалось определить.</summary>
    WindowsAccountInfo? GetCurrentAccount();
}
