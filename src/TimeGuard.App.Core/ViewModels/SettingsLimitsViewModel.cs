using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using TimeGuard.Agent;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Formatting;
using TimeGuard.App.Core.Services;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Секция лимитов по дням и часа сброса. Проверяет ввод до отправки, отправляет
/// только изменённые значения и передаёт PIN ребёнка в защищённые запросы.
/// </summary>
public sealed class SettingsLimitsViewModel : ObservableObject
{
    private static readonly DayOfWeek[] WeekDays =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday,
    ];

    private readonly IAgentServiceClient _client;
    private readonly Dictionary<DayOfWeek, int> _originalLimits = [];
    private string _resetHourText = string.Empty;
    private int _originalResetHour;
    private string _statusMessage = string.Empty;
    private StatusMessageKind _statusKind = StatusMessageKind.None;
    private bool _isBusy;
    private string? _pin;
    private ControlOverrideKind _controlOverride = ControlOverrideKind.None;
    private DateTime? _controlOverrideExpiresLocal;
    private string _pauseHoursText = "1";

    public SettingsLimitsViewModel(IAgentServiceClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        Days = [];
        SaveCommand = new AsyncRelayCommand(
            async () => await SaveAsync().ConfigureAwait(true),
            onError: ex => SetStatus(ex.Message, StatusMessageKind.Error));
        GrantBonusDayCommand = new AsyncRelayCommand(
            async () => await GrantBonusDayAsync().ConfigureAwait(true),
            () => !IsBusy,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        GrantPauseCommand = new AsyncRelayCommand(
            async () => await GrantControlPauseAsync().ConfigureAwait(true),
            () => !IsBusy,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        CancelControlOverrideCommand = new AsyncRelayCommand(
            async () => await CancelControlOverrideAsync().ConfigureAwait(true),
            () => !IsBusy && HasControlOverride,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
    }

    public ObservableCollection<DayLimitItemViewModel> Days { get; }

    public string ResetHourText
    {
        get => _resetHourText;
        set
        {
            if (SetProperty(ref _resetHourText, value ?? string.Empty))
            {
                RaiseUnsavedChangesProperties();
            }
        }
    }

    /// <summary>Есть ли введённые значения, отличающиеся от сохранённых в службе.</summary>
    public bool HasUnsavedChanges
    {
        get
        {
            if (Days.Count == 0)
            {
                return false;
            }

            foreach (var item in Days)
            {
                if (!item.TryGetTotalMinutes(out var minutes)
                    || !_originalLimits.TryGetValue(item.Day, out var original)
                    || original != minutes)
                {
                    return true;
                }
            }

            return !TryParseInt(ResetHourText, out var resetHour)
                   || resetHour != _originalResetHour;
        }
    }

    public string UnsavedChangesText =>
        "Есть несохранённые изменения лимитов — нажмите «Сохранить лимиты».";

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public StatusMessageKind StatusKind
    {
        get => _statusKind;
        private set
        {
            if (SetProperty(ref _statusKind, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => StatusKind != StatusMessageKind.None;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                GrantBonusDayCommand?.RaiseCanExecuteChanged();
                GrantPauseCommand?.RaiseCanExecuteChanged();
                CancelControlOverrideCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public AsyncRelayCommand SaveCommand { get; }

    public AsyncRelayCommand GrantBonusDayCommand { get; }

    public AsyncRelayCommand GrantPauseCommand { get; }

    public AsyncRelayCommand CancelControlOverrideCommand { get; }

    public ControlOverrideKind ControlOverride => _controlOverride;

    public bool HasControlOverride => _controlOverride != ControlOverrideKind.None;

    public bool IsBonusDayActive => _controlOverride == ControlOverrideKind.BonusDay;

    public bool IsControlPaused => _controlOverride == ControlOverrideKind.Pause;

    public string PauseHoursText
    {
        get => _pauseHoursText;
        set => SetProperty(ref _pauseHoursText, value ?? string.Empty);
    }

    public string ControlOverrideText
    {
        get
        {
            var until = _controlOverrideExpiresLocal is { } expires
                ? expires.ToString("dd.MM в HH:mm", CultureInfo.InvariantCulture)
                : "сброса";
            return _controlOverride switch
            {
                ControlOverrideKind.BonusDay =>
                    $"Безлимит на сегодня действует до {until}. Запрещённые приложения остаются запрещёнными.",
                ControlOverrideKind.Pause =>
                    $"Пауза контроля действует до {until}. Время не расходуется, ограничения и запреты приложений не применяются.",
                _ => "Временные послабления не действуют.",
            };
        }
    }

    public string ControlOverrideHintText =>
        "Безлимит на сегодня снимает дневной лимит до часа сброса. Пауза контроля на 1–72 часа " +
        "полностью останавливает учёт и ограничения, время паузы сохраняется в истории дня.";

    public void Initialize(IpcStatusSnapshot status, string? pin = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        _pin = pin;
        _originalLimits.Clear();
        ClearDays();

        var settings = status.Settings ?? new IpcSettingsSnapshot();
        foreach (var day in WeekDays)
        {
            var minutes = settings.DailyLimitMinutes is not null
                          && settings.DailyLimitMinutes.TryGetValue(day, out var value)
                ? value
                : TimeGuardSettings.DefaultDailyLimitMinutes;
            _originalLimits[day] = minutes;
            var item = new DayLimitItemViewModel(day, minutes);
            item.PropertyChanged += OnDayPropertyChanged;
            Days.Add(item);
        }

        _originalResetHour = settings.ResetHour;
        ResetHourText = settings.ResetHour.ToString(CultureInfo.InvariantCulture);
        ApplyOverrideStatus(status.Accounting);
        SetStatus(string.Empty, StatusMessageKind.None);
        RaiseUnsavedChangesProperties();
    }

    public async Task<bool> GrantBonusDayAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        IsBusy = true;
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.GrantBonusDayAsync(_pin, cancellationToken))
                .ConfigureAwait(true);
            return ApplyOverrideResponse(response, "Безлимит на сегодня включён.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<bool> GrantControlPauseAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        if (!int.TryParse(PauseHoursText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            || hours < 1
            || hours > ControlOverrideRules.MaxPauseHours)
        {
            SetStatus(
                $"Укажите число часов от 1 до {ControlOverrideRules.MaxPauseHours}.",
                StatusMessageKind.Warning);
            return false;
        }

        IsBusy = true;
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.GrantControlPauseAsync(hours * 60, _pin, cancellationToken))
                .ConfigureAwait(true);
            return ApplyOverrideResponse(
                response,
                $"Контроль приостановлен на {hours} ч.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<bool> CancelControlOverrideAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        if (!HasControlOverride)
        {
            SetStatus("Активных послаблений контроля нет.", StatusMessageKind.Info);
            return false;
        }

        IsBusy = true;
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.CancelControlOverrideAsync(_pin, cancellationToken))
                .ConfigureAwait(true);
            return ApplyOverrideResponse(response, "Послабление контроля снято.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool ApplyOverrideResponse(IpcResponse response, string successMessage)
    {
        if (!response.Success || response.Status is null)
        {
            SetStatus(
                response.Success
                    ? "Служба не вернула статус."
                    : AgentCommandRunner.GetErrorMessage(response),
                StatusMessageKind.Error);
            return false;
        }

        ApplyOverrideStatus(response.Status.Accounting);
        ApplyServiceStatus(response.Status);
        SetStatus(successMessage, StatusMessageKind.Success);
        return true;
    }

    private void ApplyOverrideStatus(IpcAccountingSnapshot? accounting)
    {
        _controlOverride = accounting?.ControlOverride ?? ControlOverrideKind.None;
        _controlOverrideExpiresLocal = accounting?.ControlOverrideExpiresLocal;
        OnPropertyChanged(nameof(ControlOverride));
        OnPropertyChanged(nameof(HasControlOverride));
        OnPropertyChanged(nameof(IsBonusDayActive));
        OnPropertyChanged(nameof(IsControlPaused));
        OnPropertyChanged(nameof(ControlOverrideText));
        CancelControlOverrideCommand?.RaiseCanExecuteChanged();
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        if (Days.Count == 0)
        {
            SetStatus("Настройки ещё не загружены.", StatusMessageKind.Warning);
            return false;
        }

        var changed = new List<(DayOfWeek Day, int Minutes)>();
        foreach (var item in Days)
        {
            if (!item.TryGetTotalMinutes(out var minutes))
            {
                SetStatus(
                    $"Некорректный лимит для дня «{item.DayName}»: " +
                    "укажите часы от 0 до 24 и минуты от 0 до 59, но не больше 24 часов.",
                    StatusMessageKind.Error);
                return false;
            }

            if (!_originalLimits.TryGetValue(item.Day, out var original) || original != minutes)
            {
                changed.Add((item.Day, minutes));
            }
        }

        if (!TryParseInt(ResetHourText, out var resetHour) || resetHour is < 0 or > 23)
        {
            SetStatus(
                "Час сброса должен быть целым числом от 0 до 23.",
                StatusMessageKind.Error);
            return false;
        }

        var resetChanged = resetHour != _originalResetHour;
        if (changed.Count == 0 && !resetChanged)
        {
            SetStatus("Изменений нет.", StatusMessageKind.Info);
            return true;
        }

        IsBusy = true;
        try
        {
            IpcStatusSnapshot? lastStatus = null;
            foreach (var (day, minutes) in changed)
            {
                var response = await AgentCommandRunner.ExecuteAsync(
                        () => _client.SetLimitAsync(day, minutes, _pin, cancellationToken))
                    .ConfigureAwait(true);
                if (!response.Success)
                {
                    SetStatus(
                        AgentCommandRunner.GetErrorMessage(response),
                        StatusMessageKind.Error);
                    return false;
                }

                _originalLimits[day] = minutes;
                if (response.Status is not null)
                {
                    lastStatus = response.Status;
                }
            }

            if (resetChanged)
            {
                var response = await AgentCommandRunner.ExecuteAsync(
                        () => _client.SetResetHourAsync(resetHour, _pin, cancellationToken))
                    .ConfigureAwait(true);
                if (!response.Success)
                {
                    SetStatus(
                        AgentCommandRunner.GetErrorMessage(response),
                        StatusMessageKind.Error);
                    return false;
                }

                _originalResetHour = resetHour;
                if (response.Status is not null)
                {
                    lastStatus = response.Status;
                }
            }

            ApplyServiceStatus(lastStatus);
            SetStatus("Настройки лимитов сохранены.", StatusMessageKind.Success);
            return true;
        }
        finally
        {
            IsBusy = false;
            RaiseUnsavedChangesProperties();
        }
    }

    private void OnDayPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DayLimitItemViewModel.HoursText)
            or nameof(DayLimitItemViewModel.MinutesText))
        {
            RaiseUnsavedChangesProperties();
        }
    }

    private void ClearDays()
    {
        foreach (var item in Days)
        {
            item.PropertyChanged -= OnDayPropertyChanged;
        }

        Days.Clear();
    }

    private void RaiseUnsavedChangesProperties() =>
        OnPropertyChanged(nameof(HasUnsavedChanges));

    private void SetStatus(string message, StatusMessageKind kind)
    {
        StatusMessage = message;
        StatusKind = string.IsNullOrWhiteSpace(message) ? StatusMessageKind.None : kind;
    }

    private void ApplyServiceStatus(IpcStatusSnapshot? status)
    {
        var settings = status?.Settings;
        if (settings is null)
        {
            return;
        }

        if (settings.DailyLimitMinutes is not null)
        {
            foreach (var item in Days)
            {
                if (settings.DailyLimitMinutes.TryGetValue(item.Day, out var minutes)
                    && minutes is >= 0 and <= TimeGuardSettings.MaxDailyLimitMinutes)
                {
                    _originalLimits[item.Day] = minutes;
                    item.SetTotalMinutes(minutes);
                }
            }
        }

        if (settings.ResetHour is >= 0 and <= 23)
        {
            _originalResetHour = settings.ResetHour;
            ResetHourText = settings.ResetHour.ToString(CultureInfo.InvariantCulture);
        }

        RaiseUnsavedChangesProperties();
    }

    private static bool TryParseInt(string? text, out int value) =>
        int.TryParse(
            text?.Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out value);
}
