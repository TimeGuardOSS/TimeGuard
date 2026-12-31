using System.Globalization;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Formatting;
using TimeGuard.Core;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>Строка дневного лимита: ввод в часах и минутах с шаговыми кнопками.</summary>
public sealed class DayLimitItemViewModel : ObservableObject
{
    private const int MaxTotalMinutes = TimeGuardSettings.MaxDailyLimitMinutes;
    private const int HourStepMinutes = 60;
    private const int MinuteStepMinutes = 5;

    private string _hoursText;
    private string _minutesText;

    public DayLimitItemViewModel(DayOfWeek day, int minutes)
    {
        Day = day;
        DayName = AgentFormatting.GetDayName(day);
        _hoursText = (minutes / 60).ToString(CultureInfo.InvariantCulture);
        _minutesText = (minutes % 60).ToString(CultureInfo.InvariantCulture);
        IncreaseHoursCommand = new RelayCommand(() => AdjustMinutes(HourStepMinutes), () => CurrentMinutes() < MaxTotalMinutes);
        DecreaseHoursCommand = new RelayCommand(() => AdjustMinutes(-HourStepMinutes), () => CurrentMinutes() > 0);
        IncreaseMinutesCommand = new RelayCommand(() => AdjustMinutes(MinuteStepMinutes), () => CurrentMinutes() < MaxTotalMinutes);
        DecreaseMinutesCommand = new RelayCommand(() => AdjustMinutes(-MinuteStepMinutes), () => CurrentMinutes() > 0);
    }

    public DayOfWeek Day { get; }

    public string DayName { get; }

    public string HoursText
    {
        get => _hoursText;
        set
        {
            if (SetProperty(ref _hoursText, value ?? string.Empty))
            {
                UpdateCommandStates();
            }
        }
    }

    public string MinutesText
    {
        get => _minutesText;
        set
        {
            if (SetProperty(ref _minutesText, value ?? string.Empty))
            {
                UpdateCommandStates();
            }
        }
    }

    public RelayCommand IncreaseHoursCommand { get; }

    public RelayCommand DecreaseHoursCommand { get; }

    public RelayCommand IncreaseMinutesCommand { get; }

    public RelayCommand DecreaseMinutesCommand { get; }

    /// <summary>Проверяет ввод «часы 0–24, минуты 0–59» и сумму не больше 24 часов.</summary>
    public bool TryGetTotalMinutes(out int totalMinutes)
    {
        if (!TryParseInt(HoursText, out var hours)
            || !TryParseInt(MinutesText, out var minutes)
            || hours is < 0 or > 24
            || minutes is < 0 or > 59
            || hours * 60 + minutes > MaxTotalMinutes)
        {
            totalMinutes = 0;
            return false;
        }

        totalMinutes = hours * 60 + minutes;
        return true;
    }

    /// <summary>Устанавливает лимит из минут, раскладывая его на часы и минуты.</summary>
    public void SetTotalMinutes(int totalMinutes)
    {
        var normalized = Math.Clamp(totalMinutes, 0, MaxTotalMinutes);
        HoursText = (normalized / 60).ToString(CultureInfo.InvariantCulture);
        MinutesText = (normalized % 60).ToString(CultureInfo.InvariantCulture);
    }

    private void AdjustMinutes(int delta)
    {
        var next = Math.Clamp(CurrentMinutes() + delta, 0, MaxTotalMinutes);
        SetTotalMinutes(next);
    }

    private int CurrentMinutes()
    {
        var hours = TryParseInt(HoursText, out var parsedHours) ? parsedHours : 0;
        var minutes = TryParseInt(MinutesText, out var parsedMinutes) ? parsedMinutes : 0;
        return Math.Clamp(hours * 60 + minutes, 0, MaxTotalMinutes);
    }

    private void UpdateCommandStates()
    {
        IncreaseHoursCommand.RaiseCanExecuteChanged();
        DecreaseHoursCommand.RaiseCanExecuteChanged();
        IncreaseMinutesCommand.RaiseCanExecuteChanged();
        DecreaseMinutesCommand.RaiseCanExecuteChanged();
    }

    private static bool TryParseInt(string? text, out int value) =>
        int.TryParse(
            text?.Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out value);
}
