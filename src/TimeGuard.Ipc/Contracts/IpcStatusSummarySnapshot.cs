namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Облегчённый снимок статуса для агента: только текущий учёт и пороги предупреждений,
/// без полных настроек, правил и расхода по приложениям.
/// </summary>
public sealed record IpcStatusSummarySnapshot
{
    public required IpcAccountingSummarySnapshot Accounting { get; init; }

    /// <summary>Пороги предупреждений об остатке лимита в минутах (по убыванию).</summary>
    public List<int> WarningThresholdMinutes { get; init; } = [];

    /// <summary>
    /// Можно ли запросить дополнительное время через Telegram (токен задан, бот готов,
    /// чат привязан). Без токена, имени бота и chat id.
    /// </summary>
    public bool TelegramApprovalAvailable { get; init; }
}
