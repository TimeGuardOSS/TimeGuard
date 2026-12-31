namespace TimeGuard.Ipc.Contracts;

/// <summary>Полный снимок статуса службы: настройки и текущий учёт.</summary>
public sealed record IpcStatusSnapshot
{
    public required IpcSettingsSnapshot Settings { get; init; }

    public required IpcAccountingSnapshot Accounting { get; init; }
}
