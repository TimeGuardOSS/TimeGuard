using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Обнаружение существующей установки и остановка службы и процессов агента.</summary>
internal sealed class PrepareExistingStep : IInstallationStep
{
    private readonly IInstallationProbe _probe;
    private readonly IServiceManager _services;
    private readonly ISystemIntegration _system;

    public PrepareExistingStep(
        IInstallationProbe probe,
        IServiceManager services,
        ISystemIntegration system)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _system = system ?? throw new ArgumentNullException(nameof(system));
    }

    public async Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        var log = run.Log;
        reporter.Begin(SetupStepKind.PrepareExisting);
        var existing = _probe.Detect(run.Paths);
        run.ExistingInstallation = existing;
        log.Info(existing.IsInstalled
            ? $"Обнаружена существующая установка: служба={(existing.ServiceExists ? "есть" : "нет")}, каталог={(existing.InstallDirectoryExists ? "есть" : "нет")}, версия={existing.RegisteredVersion ?? "не указана"}, PIN={(existing.PinSet ? "задан" : "не задан")}."
            : "Существующая установка не обнаружена.");

        if (existing.ServiceExists)
        {
            log.Info("Остановка существующей службы TimeGuardSvc.");
            await _services
                .StopAsync(
                    TimeSpan.FromSeconds(SetupConstants.DefaultServiceStopTimeoutSeconds),
                    log,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await _system
            .StopAgentProcessesAsync(run.Paths.InstallDirectory, log, cancellationToken)
            .ConfigureAwait(false);
        reporter.Complete(
            SetupStepKind.PrepareExisting,
            existing.IsInstalled ? "Существующая установка остановлена, данные сохраняются" : "Чистая установка");
    }
}
