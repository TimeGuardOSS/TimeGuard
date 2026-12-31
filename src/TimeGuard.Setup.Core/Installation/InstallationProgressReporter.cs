namespace TimeGuard.Setup.Core.Installation;

/// <summary>
/// Распределяет общий прогресс установки по этапам с весами и сообщает события UI.
/// </summary>
internal sealed class InstallationProgressReporter
{
    private static readonly IReadOnlyDictionary<SetupStepKind, double> Weights =
        new Dictionary<SetupStepKind, double>
        {
            [SetupStepKind.ExtractPayload] = 20,
            [SetupStepKind.PrepareExisting] = 5,
            [SetupStepKind.CopyFiles] = 20,
            [SetupStepKind.ApplyAcl] = 5,
            [SetupStepKind.RegisterService] = 10,
            [SetupStepKind.StartService] = 15,
            [SetupStepKind.CreateShortcuts] = 5,
            [SetupStepKind.RegisterUninstall] = 5,
            [SetupStepKind.SetPin] = 15,
        };

    private readonly IProgress<SetupProgressEvent>? _progress;
    private readonly IReadOnlyList<SetupStepDefinition> _steps;
    private readonly double _totalWeight;
    private readonly Dictionary<SetupStepKind, double> _fractions = new();

    public InstallationProgressReporter(
        IProgress<SetupProgressEvent>? progress,
        IReadOnlyList<SetupStepDefinition> steps)
    {
        _progress = progress;
        _steps = steps ?? throw new ArgumentNullException(nameof(steps));
        _totalWeight = steps.Sum(step => Weights[step.Kind]);
        foreach (var step in steps)
        {
            _fractions[step.Kind] = 0;
        }
    }

    public SetupStepKind CurrentStep { get; private set; }

    public void Begin(SetupStepKind step)
    {
        CurrentStep = step;
        _fractions[step] = 0;
        Report(step, SetupStepStatus.Running, 0, null);
    }

    public void ReportFraction(SetupStepKind step, double fraction, string? detail)
    {
        _fractions[step] = Math.Clamp(fraction, 0, 1);
        Report(step, SetupStepStatus.Running, _fractions[step], detail);
    }

    public void Complete(SetupStepKind step, string? detail)
    {
        _fractions[step] = 1;
        Report(step, SetupStepStatus.Succeeded, 1, detail);
    }

    public void Skip(SetupStepKind step, string? detail)
    {
        _fractions[step] = 1;
        Report(step, SetupStepStatus.Skipped, 1, detail);
    }

    public void Warning(SetupStepKind step, string? detail)
    {
        _fractions[step] = 1;
        Report(step, SetupStepStatus.Warning, 1, detail);
    }

    public void Failure(SetupStepKind step, string? detail)
    {
        Report(step, SetupStepStatus.Failed, _fractions[step], detail);
    }

    public void Finish()
    {
        // Итоговое событие отправляет ViewModel после завершения шага; здесь только
        // гарантируем, что последний этап не остался в состоянии Running.
    }

    private void Report(SetupStepKind step, SetupStepStatus status, double stepFraction, string? detail)
    {
        var overall = ComputeOverall(step, stepFraction);
        _progress?.Report(SetupProgressEvent.ForStep(step, status, stepFraction, overall, detail));
    }

    private double ComputeOverall(SetupStepKind current, double currentFraction)
    {
        var sum = 0.0;
        foreach (var step in _steps)
        {
            sum += step.Kind == current
                ? Weights[step.Kind] * currentFraction
                : Weights[step.Kind] * _fractions[step.Kind];
        }

        return _totalWeight <= 0 ? 0 : Math.Clamp(sum / _totalWeight, 0, 1);
    }
}
