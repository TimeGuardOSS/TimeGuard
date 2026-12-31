namespace TimeGuard.Setup.Core.Installation;

/// <summary>Один явный шаг конвейера установки TimeGuard.</summary>
internal interface IInstallationStep
{
    Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken);
}
