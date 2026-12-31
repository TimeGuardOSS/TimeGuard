using TimeGuard.Core;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Облегчённый снимок учёта времени за текущий логический день без разбивки по приложениям.</summary>
public sealed record IpcAccountingSummarySnapshot
{
    public string LogicalDay { get; init; } = string.Empty;

    public long LimitMs { get; init; }

    public long BonusMs { get; init; }

    public long SpentMs { get; init; }

    public long RemainingMs { get; init; }

    public bool IsExhausted { get; init; }

    /// <summary>Активное временное послабление контроля.</summary>
    public ControlOverrideKind ControlOverride { get; init; }

    /// <summary>Локальное время окончания активного послабления.</summary>
    public DateTime? ControlOverrideExpiresLocal { get; init; }
}
