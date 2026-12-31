namespace TimeGuard.Ipc.Contracts;

/// <summary>Итог одного логического дня в статистике.</summary>
public sealed record IpcDayUsageSnapshot
{
    public string LogicalDay { get; init; } = string.Empty;

    public long LimitMs { get; init; }

    public long SpentMs { get; init; }

    public long RemainingMs { get; init; }

    public bool IsExhausted { get; init; }

    public bool IsToday { get; init; }

    public Dictionary<string, long> SpentByAppMs { get; init; } = [];

    /// <summary>В этот логический день выдавался безлимит на сегодня.</summary>
    public bool BonusDay { get; init; }

    /// <summary>Сколько миллисекунд в этот день действовала пауза контроля.</summary>
    public long PausedMs { get; init; }
}
