using System.Text.Json.Serialization;
using TimeGuard.Core;

namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Заявка ребёнка на дополнительное время с удалённым одобрением родителя.
/// Доступна любому опознанному пользователю без PIN: сама заявка время не начисляет.
/// </summary>
public sealed record RequestExtraTimeApprovalRequest : IpcRequest
{
    public int Minutes { get; init; } = ExtraTimeRequestRules.DefaultMinutes;

    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;
}
