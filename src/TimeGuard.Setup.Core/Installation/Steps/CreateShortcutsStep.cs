using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Ярлыки в меню «Пуск» и (опционально) на общем рабочем столе.</summary>
internal sealed class CreateShortcutsStep : IInstallationStep
{
    private readonly ISystemIntegration _system;

    public CreateShortcutsStep(ISystemIntegration system)
    {
        _system = system ?? throw new ArgumentNullException(nameof(system));
    }

    public async Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        reporter.Begin(SetupStepKind.CreateShortcuts);
        var startMenuShortcut = new ShortcutDefinition(
            run.Paths.StartMenuShortcutPath,
            run.Paths.AppExePath,
            SetupConstants.SettingsArguments,
            run.Paths.InstallDirectory,
            SetupConstants.ShortcutDescription);
        await _system
            .CreateShortcutAsync(startMenuShortcut, run.Log, cancellationToken)
            .ConfigureAwait(false);
        run.CreatedShortcuts.Add(startMenuShortcut.ShortcutPath);
        if (run.Request.CreateDesktopShortcut)
        {
            var desktopShortcut = startMenuShortcut with
            {
                ShortcutPath = run.Paths.DesktopShortcutPath,
            };
            await _system
                .CreateShortcutAsync(desktopShortcut, run.Log, cancellationToken)
                .ConfigureAwait(false);
            run.CreatedShortcuts.Add(desktopShortcut.ShortcutPath);
        }

        reporter.Complete(
            SetupStepKind.CreateShortcuts,
            run.Request.CreateDesktopShortcut ? "Меню «Пуск» и рабочий стол" : "Меню «Пуск»");
    }
}
