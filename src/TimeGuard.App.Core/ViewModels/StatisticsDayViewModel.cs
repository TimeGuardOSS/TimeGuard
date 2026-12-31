using TimeGuard.App.Core.Formatting;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>Один логический день в карточке статистики.</summary>
public sealed class StatisticsDayViewModel
{
    public StatisticsDayViewModel(IpcDayUsageSnapshot day)
    {
        ArgumentNullException.ThrowIfNull(day);
        LogicalDay = day.LogicalDay;
        IsToday = day.IsToday;
        DayText = AgentFormatting.FormatDayLabel(day.LogicalDay, day.IsToday);
        CardTitle = AgentFormatting.FormatDayCardTitle(day.LogicalDay, day.IsToday);
        Limit = TimeSpan.FromMilliseconds(Math.Max(0, day.LimitMs));
        Spent = TimeSpan.FromMilliseconds(Math.Max(0, day.SpentMs));
        Remaining = TimeSpan.FromMilliseconds(Math.Max(0, day.RemainingMs));
        IsExhausted = day.IsExhausted;
        LimitText = AgentFormatting.FormatDuration(Limit);
        SpentText = AgentFormatting.FormatDuration(Spent);
        RemainingText = AgentFormatting.FormatDuration(Remaining);
        SpentOfLimitText = $"{SpentText} из {AgentFormatting.FormatCompactDuration(Limit)}";
        StatusText = IsExhausted ? "Лимит исчерпан" : $"Осталось {RemainingText}";
        SpentPercent = day.LimitMs > 0
            ? Math.Clamp(day.SpentMs * 100.0 / day.LimitMs, 0, 100)
            : day.SpentMs > 0 ? 100 : 0;
    }

    public string LogicalDay { get; }

    public bool IsToday { get; }

    public string DayText { get; }

    /// <summary>Заголовок карточки дня: «Сегодня, …» или «День недели, дата».</summary>
    public string CardTitle { get; }

    public TimeSpan Limit { get; }

    public TimeSpan Spent { get; }

    public TimeSpan Remaining { get; }

    public string LimitText { get; }

    public string SpentText { get; }

    public string RemainingText { get; }

    /// <summary>Подпись расхода в карточке: «1 ч 30 мин из 3 ч».</summary>
    public string SpentOfLimitText { get; }

    /// <summary>Заполненность полосы «израсходовано / лимит» в процентах (0–100).</summary>
    public double SpentPercent { get; }

    public bool IsExhausted { get; }

    public string StatusText { get; }
}
