using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Регистрация службы TimeGuardSvc в SCM.</summary>
internal sealed class RegisterServiceStep : IInstallationStep
{
    private readonly IServiceManager _services;

    public RegisterServiceStep(IServiceManager services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    public async Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        reporter.Begin(SetupStepKind.RegisterService);
        var registration = new ServiceRegistration(
            SetupConstants.ServiceDisplayName,
            SetupConstants.ServiceDescription,
            $"\"{run.Paths.ServiceExePath}\"");
        await _services
            .RegisterAsync(registration, run.Log, cancellationToken)
            .ConfigureAwait(false);
        run.ServiceRegistered = true;
        reporter.Complete(SetupStepKind.RegisterService, registration.DisplayName);
        run.Log.Info($"Служба {SetupConstants.ServiceName} зарегистрирована.");
    }
}
