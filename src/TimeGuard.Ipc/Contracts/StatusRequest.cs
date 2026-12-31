using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Запрос текущего статуса и настроек. Доступен обычным пользователям.</summary>
public sealed record StatusRequest : IpcRequest
{
    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;

    // Статус опрашивается агентом периодически; успешный ответ не пишем на уровне Information.
    [JsonIgnore]
    public override bool LogSuccessfulExecution => false;
}
