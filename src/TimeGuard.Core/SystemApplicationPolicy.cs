namespace TimeGuard.Core;

/// <summary>
/// Классификация системных приложений Windows для скрытия их из списка наблюдаемых
/// приложений в настройках. Системными считаются правила по умолчанию, содержимое
/// <c>%SystemRoot%\SystemApps</c>, известные системные процессы, расположенные под
/// <c>%SystemRoot%</c>, и служебные компоненты Windows Defender; пользовательские
/// инструменты и Store-приложения не затрагиваются.
/// </summary>
public static class SystemApplicationPolicy
{
    private const string SystemAppsFolder = @"SYSTEMAPPS\";
    private const string WindowsDefenderFolder = @"\WINDOWS DEFENDER\";

    // Системные компоненты из наблюдаемого списка, не входящие в SystemProcessPolicy
    // (защита процессов и резервный учёт не должны расширяться из-за фильтра UI).
    private static readonly HashSet<string> AdditionalSystemApplicationNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "mobsync.exe",
            "smartscreen.exe",
            "userinit.exe",
            "wlrmdr.exe",
        };

    public static bool IsSystemApplication(
        string? path,
        string systemRoot = TimeGuardSettings.DefaultSystemRoot)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(systemRoot))
        {
            return false;
        }

        string normalized;
        string root;
        try
        {
            normalized = PathNormalizer.Normalize(path, systemRoot);
            root = PathNormalizer.Normalize(systemRoot, systemRoot).TrimEnd('\\');
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return false;
        }

        if (DefaultAppRules.Create(systemRoot).Any(rule =>
                !string.IsNullOrWhiteSpace(rule.Path)
                && string.Equals(
                    PathNormalizer.Normalize(rule.Path!, systemRoot),
                    normalized,
                    StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (normalized.Contains(WindowsDefenderFolder, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var rootPrefix = root + "\\";
        if (!normalized.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var relative = normalized[rootPrefix.Length..];
        var isUnderSystemApps = relative.StartsWith(SystemAppsFolder, StringComparison.OrdinalIgnoreCase);
        return isUnderSystemApps
               || SystemProcessPolicy.IsSystemProcessName(normalized)
               || IsAdditionalSystemApplicationName(normalized);
    }

    private static bool IsAdditionalSystemApplicationName(string normalizedPath)
    {
        var index = normalizedPath.LastIndexOf('\\');
        var fileName = index >= 0 ? normalizedPath[(index + 1)..] : normalizedPath;
        return AdditionalSystemApplicationNames.Contains(fileName);
    }
}
