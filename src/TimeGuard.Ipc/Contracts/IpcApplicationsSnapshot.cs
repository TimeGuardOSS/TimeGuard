namespace TimeGuard.Ipc.Contracts;

/// <summary>Снимок недавних и наблюдаемых приложений, отсортированных по последнему наблюдению.</summary>
public sealed record IpcApplicationsSnapshot
{
    public List<IpcApplicationSnapshot> Items { get; init; } = [];
}
