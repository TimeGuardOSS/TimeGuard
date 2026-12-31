using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Необязательная установка первоначального PIN через IPC после запуска службы.</summary>
internal sealed class SetPinStep : IInstallationStep
{
    private readonly IPinSetter _pinSetter;
    private readonly PinSetupService _pinSetup;

    public SetPinStep(IPinSetter pinSetter, PinSetupService pinSetup)
    {
        _pinSetter = pinSetter ?? throw new ArgumentNullException(nameof(pinSetter));
        _pinSetup = pinSetup ?? throw new ArgumentNullException(nameof(pinSetup));
    }

    public async Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        var log = run.Log;
        if (!run.PinRequested)
        {
            reporter.Skip(SetupStepKind.SetPin, "PIN не задавался в мастере");
            return;
        }

        var existing = run.ExistingInstallation
            ?? throw new InvalidOperationException("Не выполнена подготовка существующей установки.");
        if (existing.PinSet)
        {
            run.PinMessage = "PIN уже задан ранее и сохранён; установщик его не изменяет.";
            reporter.Skip(SetupStepKind.SetPin, run.PinMessage);
            log.Info(run.PinMessage);
            return;
        }

        reporter.Begin(SetupStepKind.SetPin);
        var pinResult = await _pinSetup
            .SetInitialPinAsync(_pinSetter, run.Request.Pin!, log, cancellationToken)
            .ConfigureAwait(false);
        if (pinResult.Succeeded)
        {
            run.PinSet = true;
            reporter.Complete(SetupStepKind.SetPin, "PIN установлен");
        }
        else
        {
            run.PinMessage = pinResult.Message ?? "Не удалось установить PIN.";
            reporter.Warning(SetupStepKind.SetPin, run.PinMessage);
            log.Warn($"Установка завершена без PIN: {run.PinMessage}");
        }
    }
}
