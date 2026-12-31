namespace TimeGuard.Core;

/// <summary>
/// Список системных компонентов Windows, которые по умолчанию считаются безлимитными.
/// Используются только точные пути. Перечень относится к MVP и требует проверки актуальных
/// путей на Windows 10 LTSC 2021 и Windows 11 x64 (см. ROADMAP.md, фаза 3).
/// </summary>
public static class DefaultAppRules
{
    private static readonly string[] RelativePaths =
    [
        @"explorer.exe",
        @"ImmersiveControlPanel\SystemSettings.exe",
        @"System32\LogonUI.exe",
        @"System32\consent.exe",
        @"System32\ApplicationFrameHost.exe",
        @"System32\RuntimeBroker.exe",
        @"System32\dwm.exe",
        @"System32\ctfmon.exe",
        @"SystemApps\ShellExperienceHost_cw5n1h2txyewy\ShellExperienceHost.exe",
        @"SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartMenuExperienceHost.exe",
        @"SystemApps\Microsoft.Windows.Search_cw5n1h2txyewy\SearchApp.exe",
        @"SystemApps\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\SearchHost.exe",
        @"SystemApps\Microsoft.LockApp_cw5n1h2txyewy\LockApp.exe",
    ];

    public static IReadOnlyList<AppRule> Create(string systemRoot = TimeGuardSettings.DefaultSystemRoot)
    {
        if (string.IsNullOrWhiteSpace(systemRoot))
        {
            throw new ArgumentException("SystemRoot не может быть пустым.", nameof(systemRoot));
        }

        var root = systemRoot.Trim().TrimEnd('\\', '/');
        return RelativePaths
            .Select(relative => AppRule.CreatePath(root + @"\" + relative, AppStatus.Unlimited, systemRoot))
            .ToList();
    }
}
