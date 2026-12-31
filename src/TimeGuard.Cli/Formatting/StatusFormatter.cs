using System.Globalization;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Formatting;

/// <summary>Форматирование полного снимка статуса службы в понятный текст для консоли.</summary>
internal static class StatusFormatter
{
    private static readonly DayOfWeek[] DaysInDisplayOrder =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday,
    ];

    public static void Write(TextWriter writer, IpcStatusSnapshot status)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(status);

        var settings = status.Settings
                       ?? throw new InvalidDataException("В ответе службы отсутствует снимок настроек.");
        var accounting = status.Accounting
                         ?? throw new InvalidDataException("В ответе службы отсутствует снимок учёта.");

        WriteAccounting(writer, accounting);
        WriteSettings(writer, settings);
    }

    private static void WriteAccounting(TextWriter writer, IpcAccountingSnapshot accounting)
    {
        var logicalDay = string.IsNullOrWhiteSpace(accounting.LogicalDay)
            ? "не инициализирован"
            : accounting.LogicalDay;
        writer.WriteLine($"Логический день: {logicalDay}");
        writer.WriteLine("Учёт времени:");
        writer.WriteLine($"  Лимит с бонусом: {DurationFormatter.Format(accounting.LimitMs)}");
        writer.WriteLine($"  Бонус за день: {DurationFormatter.Format(accounting.BonusMs)}");
        writer.WriteLine($"  Израсходовано: {DurationFormatter.Format(accounting.SpentMs)}");
        writer.WriteLine($"  Осталось: {DurationFormatter.Format(accounting.RemainingMs)}");
        writer.WriteLine($"  Лимит исчерпан: {FormatBool(accounting.IsExhausted)}");
        writer.WriteLine($"  Откат часов: {FormatBool(accounting.ClockRollbackDetected)}");

        if (accounting.SpentByAppMs is null || accounting.SpentByAppMs.Count == 0)
        {
            writer.WriteLine("  Учёт по приложениям: нет");
            return;
        }

        writer.WriteLine("  Учёт по приложениям:");
        foreach (var pair in accounting.SpentByAppMs
                     .OrderByDescending(item => item.Value)
                     .ThenBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
        {
            writer.WriteLine($"    {pair.Key}: {DurationFormatter.Format(pair.Value)}");
        }
    }

    private static void WriteSettings(TextWriter writer, IpcSettingsSnapshot settings)
    {
        writer.WriteLine("Настройки:");
        writer.WriteLine($"  Сброс дня: {settings.ResetHour.ToString("00", CultureInfo.InvariantCulture)}:00");
        writer.WriteLine($"  PIN: {(settings.HasPin ? "задан" : "не задан")}");
        writer.WriteLine($"  SystemRoot: {settings.SystemRoot}");
        writer.WriteLine("Лимиты по дням:");

        var limits = settings.DailyLimitMinutes ?? [];
        foreach (var day in DaysInDisplayOrder)
        {
            var minutes = limits.TryGetValue(day, out var value)
                ? value
                : TimeGuardSettings.DefaultDailyLimitMinutes;
            writer.WriteLine($"  {DayFormatter.Format(day)}: {minutes.ToString(CultureInfo.InvariantCulture)} мин");
        }

        var rules = settings.AppRules ?? [];
        writer.WriteLine($"Правила приложений ({rules.Count.ToString(CultureInfo.InvariantCulture)}):");
        if (rules.Count == 0)
        {
            writer.WriteLine("  нет");
            return;
        }

        foreach (var rule in rules)
        {
            writer.WriteLine($"  {FormatRule(rule)}");
        }
    }

    private static string FormatRule(IpcRuleSnapshot rule)
    {
        var targets = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(rule.Path))
        {
            targets.Add(rule.Path);
        }

        if (!string.IsNullOrWhiteSpace(rule.Sha256))
        {
            targets.Add($"SHA-256: {rule.Sha256}");
        }

        var target = targets.Count == 0 ? "(не задано)" : string.Join("; ", targets);
        return $"[{FormatStatus(rule.Status)}] {target}";
    }

    private static string FormatStatus(AppStatus status) => status switch
    {
        AppStatus.Normal => "обычное",
        AppStatus.Unlimited => "безлимит",
        AppStatus.Forbidden => "запрет",
        _ => ((int)status).ToString(CultureInfo.InvariantCulture),
    };

    private static string FormatBool(bool value) => value ? "да" : "нет";
}
