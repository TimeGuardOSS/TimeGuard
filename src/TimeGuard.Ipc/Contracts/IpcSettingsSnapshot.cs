namespace TimeGuard.Ipc.Contracts;

/// <summary>Снимок применённых настроек службы.</summary>
public sealed record IpcSettingsSnapshot
{
    public int ResetHour { get; init; }

    public string SystemRoot { get; init; } = string.Empty;

    public Dictionary<DayOfWeek, int> DailyLimitMinutes { get; init; } = [];

    public List<IpcRuleSnapshot> AppRules { get; init; } = [];

    /// <summary>Пороги предупреждений об остатке лимита в минутах (по убыванию).</summary>
    public List<int> WarningThresholdMinutes { get; init; } = [];

    /// <summary>Установлен ли PIN (сам хеш и соль наружу не передаются).</summary>
    public bool HasPin { get; init; }
}
