namespace TimeGuard.Agent;

/// <summary>
/// Приложение на переднем плане текущей сессии, его SHA-256 и идентификатор процесса
/// (если удалось получить).
/// </summary>
public sealed record ForegroundApplication(
    string ExecutablePath,
    string? Sha256 = null,
    int? ProcessId = null);
