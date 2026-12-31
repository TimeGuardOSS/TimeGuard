using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Получить статус заявки на дополнительное время по идентификатору.
/// Доступно опознанному пользователю; служба отдаёт статус только создателю заявки
/// или администратору.
/// </summary>
public sealed record ExtraTimeApprovalStatusRequest : IpcRequest
{
    public string RequestId { get; init; } = string.Empty;

    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;

    // Агент опрашивает статус ожидающей заявки несколько раз в секунду.
    [JsonIgnore]
    public override bool LogSuccessfulExecution => false;
}
