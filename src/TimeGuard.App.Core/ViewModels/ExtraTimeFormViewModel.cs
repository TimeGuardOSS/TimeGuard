using System.Globalization;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Общие поля формы «Добавить время»: количество минут, PIN (только для ребёнка),
/// ошибка и признак выполнения. Используется окном «Время вышло» и диалогом из «Обзора».
/// </summary>
public sealed class ExtraTimeFormViewModel : ObservableObject
{
    private const int MinutesStep = 5;
    private string _minutesText = ExtraTimeRules.DefaultMinutes.ToString(CultureInfo.InvariantCulture);
    private string _pin = string.Empty;
    private bool _showPin;
    private string _error = string.Empty;
    private bool _isBusy;
    private bool _isWaitingForApproval;
    private string _approvalCountdownText = string.Empty;

    public ExtraTimeFormViewModel(bool requiresPin)
    {
        RequiresPin = requiresPin;
        IncreaseMinutesCommand = new RelayCommand(() => StepMinutes(MinutesStep));
        DecreaseMinutesCommand = new RelayCommand(() => StepMinutes(-MinutesStep));
        Preset15Command = new RelayCommand(() => SetMinutes(15));
        Preset30Command = new RelayCommand(() => SetMinutes(30));
        Preset60Command = new RelayCommand(() => SetMinutes(60));
    }

    /// <summary>В сессии ребёнка для добавления времени нужен PIN.</summary>
    public bool RequiresPin { get; }

    /// <summary>Количество минут текстом; допускаются только цифры.</summary>
    public string MinutesText
    {
        get => _minutesText;
        set => SetProperty(ref _minutesText, ExtraTimeRules.Sanitize(value));
    }

    public string Pin
    {
        get => _pin;
        set => SetProperty(ref _pin, PinRules.Sanitize(value));
    }

    public bool ShowPin
    {
        get => _showPin;
        set => SetProperty(ref _showPin, value);
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(_error);

    public bool IsBusy
    {
        get => _isBusy;
        internal set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
            }
        }
    }

    /// <summary>Заявка отправлена родителю и ожидает решения; поля формы заблокированы.</summary>
    public bool IsWaitingForApproval
    {
        get => _isWaitingForApproval;
        internal set
        {
            if (SetProperty(ref _isWaitingForApproval, value))
            {
                OnPropertyChanged(nameof(IsIdle));
            }
        }
    }

    /// <summary>Форма доступна для ввода и действий (нет выполнения и ожидания ответа).</summary>
    public bool IsIdle => !_isBusy && !_isWaitingForApproval;

    /// <summary>Текст состояния ожидания подтверждения родителя.</summary>
    public string WaitingMessage => "Ожидает подтверждения родителя…";

    /// <summary>Обратный отсчёт до истечения срока заявки; пусто вне ожидания.</summary>
    public string ApprovalCountdownText
    {
        get => _approvalCountdownText;
        private set => SetProperty(ref _approvalCountdownText, value);
    }

    public void SetApprovalCountdown(string? text) =>
        ApprovalCountdownText = text ?? string.Empty;

    public RelayCommand IncreaseMinutesCommand { get; }

    public RelayCommand DecreaseMinutesCommand { get; }

    public RelayCommand Preset15Command { get; }

    public RelayCommand Preset30Command { get; }

    public RelayCommand Preset60Command { get; }

    /// <summary>Устанавливает количество минут в пределах 1–1440.</summary>
    public void SetMinutes(int minutes)
    {
        var normalized = Math.Clamp(minutes, ExtraTimeRules.MinMinutes, ExtraTimeRules.MaxMinutes);
        MinutesText = normalized.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Проверяет только количество минут (для запроса родителю без PIN).
    /// При ошибке текст показывается в форме, введённое значение сохраняется.
    /// </summary>
    public bool ValidateMinutes(out int minutes)
    {
        if (!ExtraTimeRules.TryParse(MinutesText, out minutes))
        {
            SetError(ExtraTimeRules.InvalidMinutesMessage);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Проверяет форму в порядке «минуты → PIN». При ошибке поля сохраняются,
    /// а текст ошибки показывается в форме.
    /// </summary>
    public bool Validate(out int minutes)
    {
        if (!ValidateMinutes(out minutes))
        {
            return false;
        }

        if (RequiresPin)
        {
            if (string.IsNullOrWhiteSpace(_pin))
            {
                SetError("Введите PIN.");
                return false;
            }

            if (!PinRules.IsValid(_pin))
            {
                SetError("PIN должен содержать 4–8 цифр.");
                return false;
            }
        }

        SetError(string.Empty);
        return true;
    }

    /// <summary>Очищает PIN и его показ, сохраняя выбранное время.</summary>
    public void ClearPin()
    {
        Pin = string.Empty;
        ShowPin = false;
    }

    /// <summary>Сбрасывает форму к значениям по умолчанию при повторном открытии окна.</summary>
    public void Reset()
    {
        IsWaitingForApproval = false;
        ApprovalCountdownText = string.Empty;
        MinutesText = ExtraTimeRules.DefaultMinutes.ToString(CultureInfo.InvariantCulture);
        ClearPin();
        SetError(string.Empty);
    }

    public void SetError(string? message) => Error = message ?? string.Empty;

    private void StepMinutes(int delta)
    {
        var current = ExtraTimeRules.TryParse(MinutesText, out var parsed)
            ? parsed
            : ExtraTimeRules.DefaultMinutes;
        SetMinutes(current + delta);
    }
}
