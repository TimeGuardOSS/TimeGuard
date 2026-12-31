using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Запуск службы и ожидание состояния Running.</summary>
internal sealed class StartServiceStep : IInstallationStep
{
    private readonly IServiceManager _services;

    public StartServiceStep(IServiceManager services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    public async Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        reporter.Begin(SetupStepKind.StartService);
        await _services
            .StartAsync(
                TimeSpan.FromSeconds(SetupConstants.DefaultServiceStartTimeoutSeconds),
                run.Log,
                cancellationToken)
            .ConfigureAwait(false);
        run.ServiceStarted = true;
        reporter.Complete(SetupStepKind.StartService, "Служба запущена");
        run.Log.Info($"Служба {SetupConstants.ServiceName} запущена.");
    }
}
