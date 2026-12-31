using TimeGuard.Cli.Formatting;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Tests;

public sealed class FormattingTests
{
    [Theory]
    [InlineData(0, "0 мин")]
    [InlineData(500, "< 1 с")]
    [InlineData(45_000, "45 с")]
    [InlineData(90_000, "1 мин 30 с")]
    [InlineData(900_000, "15 мин")]
    [InlineData(10_800_000, "3 ч 0 мин")]
    [InlineData(11_700_000, "3 ч 15 мин")]
    [InlineData(3_661_000, "1 ч 1 мин 1 с")]
    [InlineData(-300_000, "-5 мин")]
    public void DurationFormatter_FormatsHumanReadable(long milliseconds, string expected)
    {
        Assert.Equal(expected, DurationFormatter.Format(milliseconds));
    }

    [Fact]
    public void StatusFormatter_WritesAccountingSettingsLimitsAndRules()
    {
        using var writer = new StringWriter();

        StatusFormatter.Write(writer, CliTestData.CreateStatus(hasPin: true));
        var output = writer.ToString();

        Assert.Contains("Логический день: 2026-12-21", output);
        Assert.Contains("Учёт времени:", output);
        Assert.Contains("  Лимит с бонусом: 3 ч 15 мин", output);
        Assert.Contains("  Бонус за день: 15 мин", output);
        Assert.Contains("  Израсходовано: 1 ч 0 мин", output);
        Assert.Contains("  Осталось: 2 ч 15 мин", output);
        Assert.Contains("  Лимит исчерпан: нет", output);
        Assert.Contains("  Откат часов: нет", output);
        Assert.Contains("  Учёт по приложениям:", output);
        Assert.Contains("    C:\\Games\\game.exe: 1 ч 0 мин", output);
        Assert.Contains("Настройки:", output);
        Assert.Contains("  Сброс дня: 04:00", output);
        Assert.Contains("  PIN: задан", output);
        Assert.Contains("  SystemRoot: C:\\Windows", output);
        Assert.Contains("Лимиты по дням:", output);
        Assert.Contains("  Пн: 180 мин", output);
        Assert.Contains("  Пт: 180 мин", output);
        Assert.Contains("Правила приложений (2):", output);
        Assert.Contains("  [безлимит] C:\\WINDOWS\\EXPLORER.EXE", output);
        Assert.Contains("  [запрет] C:\\GAMES\\BAD.EXE", output);

        var days = new[] { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };
        var positions = days.Select(day => output.IndexOf($"  {day}:", StringComparison.Ordinal)).ToArray();
        Assert.All(positions, position => Assert.True(position >= 0));
        Assert.Equal(positions.OrderBy(position => position), positions);
    }

    [Fact]
    public void StatusFormatter_HandlesEmptyDataExhaustedAndHahedRules()
    {
        var status = new IpcStatusSnapshot
        {
            Settings = new IpcSettingsSnapshot
            {
                ResetHour = 6,
                SystemRoot = @"C:\Custom",
                DailyLimitMinutes = [],
                AppRules =
                [
                    new IpcRuleSnapshot
                    {
                        Path = @"C:\APP.EXE",
                        Sha256 = new string('c', 64),
                        Status = AppStatus.Unlimited,
                    },
                    new IpcRuleSnapshot
                    {
                        Sha256 = new string('d', 64),
                        Status = AppStatus.Forbidden,
                    },
                ],
                HasPin = false,
            },
            Accounting = new IpcAccountingSnapshot
            {
                LogicalDay = string.Empty,
                LimitMs = 10_800_000,
                BonusMs = 0,
                SpentMs = 10_800_000,
                RemainingMs = 0,
                IsExhausted = true,
                ClockRollbackDetected = true,
                SpentByAppMs = [],
            },
        };
        using var writer = new StringWriter();

        StatusFormatter.Write(writer, status);
        var output = writer.ToString();

        Assert.Contains("Логический день: не инициализирован", output);
        Assert.Contains("  Осталось: 0 мин", output);
        Assert.Contains("  Лимит исчерпан: да", output);
        Assert.Contains("  Откат часов: да", output);
        Assert.Contains("  Учёт по приложениям: нет", output);
        Assert.Contains("  Сброс дня: 06:00", output);
        Assert.Contains("  PIN: не задан", output);
        Assert.Contains("  Пн: 180 мин", output);
        Assert.Contains("Правила приложений (2):", output);
        Assert.Contains(
            "  [безлимит] C:\\APP.EXE; SHA-256: " + new string('c', 64),
            output);
        Assert.Contains(
            "  [запрет] SHA-256: " + new string('d', 64),
            output);
    }

    [Fact]
    public void StatusFormatter_EmptyRulesAndApps()
    {
        var status = CliTestData.CreateStatus(
            rules: [],
            spentByAppMs: new Dictionary<string, long>());
        using var writer = new StringWriter();

        StatusFormatter.Write(writer, status);
        var output = writer.ToString();

        Assert.Contains("Правила приложений (0):", output);
        Assert.Contains("  нет", output);
        Assert.Contains("  Учёт по приложениям: нет", output);
    }
}
