using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Регистрация TimeGuard в «Приложениях и возможностях».</summary>
internal sealed class RegisterUninstallStep : IInstallationStep
{
    private readonly ISystemIntegration _system;

    public RegisterUninstallStep(ISystemIntegration system)
    {
        _system = system ?? throw new ArgumentNullException(nameof(system));
    }

    public async Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        reporter.Begin(SetupStepKind.RegisterUninstall);
        var uninstallInfo = new UninstallRegistrationInfo(
            SetupConstants.UninstallEntryDisplayName,
            run.Request.Version,
            SetupConstants.Publisher,
            run.Paths.InstallDirectory,
            run.Paths.AppExePath,
            run.Paths.UninstallerExePath);
        await _system
            .RegisterUninstallAsync(uninstallInfo, run.Log, cancellationToken)
            .ConfigureAwait(false);
        run.UninstallRegistered = true;
        reporter.Complete(SetupStepKind.RegisterUninstall, run.Request.Version);
        run.Log.Info("Запись деинсталляции зарегистрирована.");
    }
}
