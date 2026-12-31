using System.Globalization;
using TimeGuard.App.Core.Formatting;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>Расход по приложению за выбранный день: иконка, доля в общем расходе дня.</summary>
public sealed class AppUsageItemViewModel
{
    public AppUsageItemViewModel(
        string path,
        long spentMs,
        long totalSpentMs,
        object? icon = null,
        bool isSystemApplication = false)
    {
        Path = path;
        FileName = AgentFormatting.GetFileName(path);
        SpentMs = Math.Max(0, spentMs);
        TotalSpentMs = Math.Max(0, totalSpentMs);
        Icon = icon;
        IsSystemApplication = isSystemApplication;
        SpentText = AgentFormatting.FormatDuration(TimeSpan.FromMilliseconds(SpentMs));

        SharePercent = TotalSpentMs > 0
            ? Math.Clamp(SpentMs * 100.0 / TotalSpentMs, 0, 100)
            : 0;
        var roundedPercent = Math.Round(SharePercent, MidpointRounding.AwayFromZero);
        ShareText = string.Create(
            CultureInfo.InvariantCulture,
            $"{roundedPercent:0}%");
    }

    public string Path { get; }

    public string FileName { get; }

    /// <summary>Готовый значок приложения для привязки Image.Source (в WPF — ImageSource).</summary>
    public object? Icon { get; }

    public long SpentMs { get; }

    public long TotalSpentMs { get; }

    public string SpentText { get; }

    /// <summary>Доля от общего расхода дня в процентах (0–100 для полосы).</summary>
    public double SharePercent { get; }

    /// <summary>Доля от общего расхода дня в виде подписи «67%».</summary>
    public string ShareText { get; }

    /// <summary>Системный компонент Windows, скрываемый фильтром по умолчанию.</summary>
    public bool IsSystemApplication { get; }
}
