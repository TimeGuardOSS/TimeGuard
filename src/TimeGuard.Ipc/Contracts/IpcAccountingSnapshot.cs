using TimeGuard.Core;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Снимок учёта времени за текущий логический день.</summary>
public sealed record IpcAccountingSnapshot
{
    public string LogicalDay { get; init; } = string.Empty;

    public long LimitMs { get; init; }

    public long BonusMs { get; init; }

    public long SpentMs { get; init; }

    public long RemainingMs { get; init; }

    public bool IsExhausted { get; init; }

    public bool ClockRollbackDetected { get; init; }

    public Dictionary<string, long> SpentByAppMs { get; init; } = [];

    /// <summary>Активное временное послабление контроля.</summary>
    public ControlOverrideKind ControlOverride { get; init; }

    /// <summary>Локальное время окончания активного послабления.</summary>
    public DateTime? ControlOverrideExpiresLocal { get; init; }

    /// <summary>Сколько миллисекунд сегодня действовала пауза контроля.</summary>
    public long PausedMs { get; init; }
}
