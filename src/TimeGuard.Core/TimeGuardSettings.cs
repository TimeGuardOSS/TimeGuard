namespace TimeGuard.Core;

/// <summary>
/// Настройки TimeGuard: лимиты по дням недели, час сброса и правила приложений.
/// </summary>
public sealed class TimeGuardSettings
{
    public const int DefaultDailyLimitMinutes = 180;
    public const int DefaultResetHour = 4;
    public const int MaxDailyLimitMinutes = 24 * 60;
    public const string DefaultSystemRoot = @"C:\Windows";

    /// <summary>Пороги предупреждений по умолчанию: за 10, 5 и 1 минуту до исчерпания лимита.</summary>
    public static IReadOnlyList<int> DefaultWarningThresholdMinutes { get; } = [10, 5, 1];

    public int ResetHour { get; set; } = DefaultResetHour;

    /// <summary>Корень Windows для раскрытия %SystemRoot% и %windir% в путях правил.</summary>
    public string SystemRoot { get; set; } = DefaultSystemRoot;

    /// <summary>Лимит в минутах для каждого дня недели. Отсутствующий день = 180 минут.</summary>
    public Dictionary<DayOfWeek, int> DailyLimitMinutes { get; set; } = CreateDefaultLimits();

    public List<AppRule> AppRules { get; set; } = [];

    /// <summary>
    /// Пороги предупреждений об остатке лимита в минутах, строго по убыванию
    /// (по умолчанию 10, 5, 1). Пустой список отключает предупреждения.
    /// </summary>
    public List<int> WarningThresholdMinutes { get; set; } = CreateDefaultWarningThresholds();

    /// <summary>
    /// Whether the service checks for a newer stable release automatically once a day.
    /// </summary>
    public bool AutoCheckForUpdates { get; set; } = true;

    public static Dictionary<DayOfWeek, int> CreateDefaultLimits()
    {
        return Enum.GetValues<DayOfWeek>()
            .ToDictionary(day => day, _ => DefaultDailyLimitMinutes);
    }

    public static List<int> CreateDefaultWarningThresholds() => [.. DefaultWarningThresholdMinutes];

    /// <summary>Настройки по умолчанию: лимит 3 часа на каждый день, сброс в 04:00, системные безлимиты.</summary>
    public static TimeGuardSettings CreateDefault(string? systemRoot = null)
    {
        var settings = new TimeGuardSettings();
        if (!string.IsNullOrWhiteSpace(systemRoot))
        {
            settings.SystemRoot = systemRoot;
        }

        settings.AppRules.AddRange(DefaultAppRules.Create(settings.SystemRoot));
        return settings;
    }

    public int GetLimitMinutes(DayOfWeek day)
    {
        return DailyLimitMinutes is not null && DailyLimitMinutes.TryGetValue(day, out var minutes)
            ? minutes
            : DefaultDailyLimitMinutes;
    }

    /// <summary>Глубокая копия настроек: изменения копии не затрагивают исходный объект.</summary>
    public TimeGuardSettings Clone()
    {
        return new TimeGuardSettings
        {
            ResetHour = ResetHour,
            SystemRoot = SystemRoot,
            DailyLimitMinutes = DailyLimitMinutes is null
                ? CreateDefaultLimits()
                : new Dictionary<DayOfWeek, int>(DailyLimitMinutes),
            WarningThresholdMinutes = WarningThresholdMinutes is null
                ? CreateDefaultWarningThresholds()
                : [.. WarningThresholdMinutes],
            AutoCheckForUpdates = AutoCheckForUpdates,
            AppRules = AppRules is null
                ? []
                : AppRules
                    .Select(rule => rule is null
                        ? null!
                        : new AppRule
                        {
                            Path = rule.Path,
                            Sha256 = rule.Sha256,
                            Status = rule.Status,
                            ChildInheritance = rule.ChildInheritance,
                        })
                    .ToList(),
        };
    }

    public int GetLimitMinutes(DateOnly logicalDay) => GetLimitMinutes(logicalDay.DayOfWeek);

    public TimeSpan GetLimit(DayOfWeek day) => TimeSpan.FromMinutes(GetLimitMinutes(day));

    public TimeSpan GetLimit(DateOnly logicalDay) => TimeSpan.FromMinutes(GetLimitMinutes(logicalDay));

    public void SetLimit(DayOfWeek day, int minutes)
    {
        ValidateLimitMinutes(minutes, nameof(minutes));
        DailyLimitMinutes ??= CreateDefaultLimits();
        DailyLimitMinutes[day] = minutes;
    }

    public void Validate()
    {
        LogicalDay.ValidateResetHour(ResetHour);

        if (string.IsNullOrWhiteSpace(SystemRoot))
        {
            throw new ArgumentException("SystemRoot не может быть пустым.", nameof(SystemRoot));
        }

        DailyLimitMinutes ??= CreateDefaultLimits();
        foreach (var (day, minutes) in DailyLimitMinutes)
        {
            if (!Enum.IsDefined(day))
            {
                throw new ArgumentException($"Неизвестный день недели: {(int)day}.", nameof(DailyLimitMinutes));
            }

            ValidateLimitMinutes(minutes, nameof(DailyLimitMinutes));
        }

        WarningThresholdMinutes ??= CreateDefaultWarningThresholds();
        ValidateWarningThresholds(WarningThresholdMinutes);

        AppRules ??= [];
        // Конструктор матрицы проверяет, что каждое правило содержит корректный путь или SHA-256.
        _ = new AppRuleMatcher(AppRules, SystemRoot);
    }

    private static void ValidateWarningThresholds(IReadOnlyList<int> thresholds)
    {
        int? previous = null;
        foreach (var minutes in thresholds)
        {
            if (minutes is < 1 or > MaxDailyLimitMinutes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(WarningThresholdMinutes),
                    minutes,
                    $"Порог предупреждения должен быть в диапазоне 1–{MaxDailyLimitMinutes} минут.");
            }

            if (previous is not null && minutes >= previous.Value)
            {
                throw new ArgumentException(
                    "Пороги предупреждений должны быть уникальными и идти строго по убыванию.",
                    nameof(WarningThresholdMinutes));
            }

            previous = minutes;
        }
    }

    private static void ValidateLimitMinutes(int minutes, string paramName)
    {
        if (minutes is < 0 or > MaxDailyLimitMinutes)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                minutes,
                $"Лимит должен быть в диапазоне 0–{MaxDailyLimitMinutes} минут.");
        }
    }
}
