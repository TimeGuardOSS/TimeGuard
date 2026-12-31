namespace TimeGuard.Core;

/// <summary>
/// Признаки системных процессов Windows, которые не являются учитываемыми
/// пользовательскими приложениями. Используется резервным учётом (такие процессы
/// не выбираются учитываемым приложением) и защитой принуждения (не закрываются).
/// Имена дополняют безлимитные правила путей по умолчанию.
/// </summary>
public static class SystemProcessPolicy
{
    private static readonly HashSet<string> SystemProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System",
        "Idle",
        "Registry",
        "Secure System",
        "Memory Compression",
        "smss.exe",
        "csrss.exe",
        "wininit.exe",
        "services.exe",
        "lsass.exe",
        "lsm.exe",
        "winlogon.exe",
        "svchost.exe",
        "dwm.exe",
        "fontdrvhost.exe",
        "logonui.exe",
        "consent.exe",
        "sihost.exe",
        "taskhostw.exe",
        "taskhost.exe",
        "TextInputHost.exe",
        "conhost.exe",
        "DllHost.exe",
        "backgroundTaskHost.exe",
        "DefenderSessionHelper.exe",
    };

    public static bool IsSystemProcess(RunningProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return IsSystemProcess(process.ExecutablePath, process.Owner);
    }

    public static bool IsSystemProcess(string? executablePath, string? owner) =>
        IsSystemProcessName(executablePath)
        || IsSystemOwner(owner)
        || IsWindowsDefenderPath(executablePath);

    public static bool IsSystemProcessName(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        var path = executablePath.Trim();
        var index = path.LastIndexOfAny(['\\', '/']);
        var fileName = index >= 0 ? path[(index + 1)..] : path;
        return SystemProcessNames.Contains(fileName);
    }

    private static bool IsWindowsDefenderPath(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        return executablePath.Replace('/', '\\')
            .Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSystemOwner(string? owner)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            return false;
        }

        var value = owner.Trim();
        return value.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase)
               || value.Equals("LocalSystem", StringComparison.OrdinalIgnoreCase)
               || value.Equals("NT AUTHORITY\\SYSTEM", StringComparison.OrdinalIgnoreCase)
               || value.EndsWith(@"\SYSTEM", StringComparison.OrdinalIgnoreCase)
               || value.EndsWith(@"\LocalSystem", StringComparison.OrdinalIgnoreCase)
               || value.StartsWith(@"NT SERVICE\", StringComparison.OrdinalIgnoreCase);
    }
}
