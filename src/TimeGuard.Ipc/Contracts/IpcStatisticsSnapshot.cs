namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Статистика за окно логических дней. <see cref="Days"/> идёт по возрастанию даты
/// и заканчивается сегодняшним днём; <see cref="Today"/> — тот же последний день.
/// </summary>
public sealed record IpcStatisticsSnapshot
{
    public required IpcDayUsageSnapshot Today { get; init; }

    public List<IpcDayUsageSnapshot> Days { get; init; } = [];
}
