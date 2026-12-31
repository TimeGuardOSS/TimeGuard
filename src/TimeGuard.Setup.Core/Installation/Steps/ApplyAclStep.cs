using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Настройка прав доступа к каталогу установки.</summary>
internal sealed class ApplyAclStep : IInstallationStep
{
    private readonly ISystemIntegration _system;

    public ApplyAclStep(ISystemIntegration system)
    {
        _system = system ?? throw new ArgumentNullException(nameof(system));
    }

    public async Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        reporter.Begin(SetupStepKind.ApplyAcl);
        await _system
            .ApplyInstallAclAsync(run.Paths.InstallDirectory, run.Log, cancellationToken)
            .ConfigureAwait(false);
        reporter.Complete(
            SetupStepKind.ApplyAcl,
            "SYSTEM и Администраторы: полный доступ; Пользователи: чтение и запуск");
        run.Log.Info("Права доступа к каталогу установки настроены.");
    }
}
