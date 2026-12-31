using TimeGuard.Setup.Core.Installation;

namespace TimeGuard.Setup.Core.ViewModels;

/// <summary>Строка списка этапов установки/удаления.</summary>
public sealed class SetupStepItem : ObservableObject
{
    private SetupStepStatus _status = SetupStepStatus.Pending;
    private double _fraction;
    private string _detail = string.Empty;

    public SetupStepItem(SetupStepDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Kind = definition.Kind;
        Title = definition.Title;
    }

    public SetupStepKind Kind { get; }

    public string Title { get; }

    public SetupStepStatus Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(IsPending));
                OnPropertyChanged(nameof(IsRunning));
                OnPropertyChanged(nameof(IsSucceeded));
                OnPropertyChanged(nameof(IsWarning));
                OnPropertyChanged(nameof(IsFailed));
                OnPropertyChanged(nameof(IsSkipped));
                OnPropertyChanged(nameof(IsFinished));
            }
        }
    }

    public double Fraction
    {
        get => _fraction;
        private set => SetProperty(ref _fraction, Math.Clamp(value, 0, 1));
    }

    public string Detail
    {
        get => _detail;
        private set => SetProperty(ref _detail, value ?? string.Empty);
    }

    public string StatusText => Status switch
    {
        SetupStepStatus.Pending => "Ожидание",
        SetupStepStatus.Running => "Выполняется",
        SetupStepStatus.Succeeded => "Готово",
        SetupStepStatus.Warning => "Предупреждение",
        SetupStepStatus.Failed => "Ошибка",
        SetupStepStatus.Skipped => "Пропущено",
        _ => string.Empty,
    };

    public bool IsPending => Status == SetupStepStatus.Pending;

    public bool IsRunning => Status == SetupStepStatus.Running;

    public bool IsSucceeded => Status == SetupStepStatus.Succeeded;

    public bool IsWarning => Status == SetupStepStatus.Warning;

    public bool IsFailed => Status == SetupStepStatus.Failed;

    public bool IsSkipped => Status == SetupStepStatus.Skipped;

    public bool IsFinished => Status is SetupStepStatus.Succeeded
        or SetupStepStatus.Warning
        or SetupStepStatus.Failed
        or SetupStepStatus.Skipped;

    public void Update(SetupStepStatus status, double fraction, string? detail)
    {
        Status = status;
        Fraction = fraction;
        if (detail is not null)
        {
            Detail = detail;
        }
    }
}
