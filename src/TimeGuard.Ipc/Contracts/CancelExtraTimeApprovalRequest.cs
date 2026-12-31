using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Отмена ребёнком своей ожидающей заявки на дополнительное время.
/// Доступна опознанному пользователю; служба проверяет владельца заявки.
/// </summary>
public sealed record CancelExtraTimeApprovalRequest : IpcRequest
{
    public string RequestId { get; init; } = string.Empty;

    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;
}
