namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Сведения о приложении на переднем плане в интерактивной сессии.
/// <see cref="ExecutablePath"/> может отсутствовать, если ОС не позволила получить путь.
/// </summary>
public sealed record ForegroundAppInfo(
    int SessionId,
    int ProcessId,
    string? ExecutablePath,
    string? Sha256 = null);
