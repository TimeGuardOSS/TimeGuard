using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Телеметрия агента: приложение на переднем плане и признак блокировки экрана.
/// PIN не требуется. Сессия отправителя определяется службой по именованному каналу
/// и в запрос не передаётся — подменить её из JSON нельзя.
/// </summary>
public sealed record AgentTelemetryRequest : IpcRequest
{
    /// <summary>Путь к исполняемому файлу приложения на переднем плане или null.</summary>
    public string? ForegroundPath { get; init; }

    /// <summary>Необязательный SHA-256 исполняемого файла на переднем плане.</summary>
    public string? ForegroundSha256 { get; init; }

    /// <summary>
    /// Необязательный PID процесса на переднем плане. Старые агенты могут его не передавать —
    /// служба в этом случае классифицирует приложение без наследования от предков.
    /// </summary>
    public int? ForegroundProcessId { get; init; }

    /// <summary>Заблокирован ли экран сессии отправителя.</summary>
    public bool ScreenLocked { get; init; }

    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;

    [JsonIgnore]
    public override bool LogSuccessfulExecution => false;
}
