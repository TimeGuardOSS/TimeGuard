using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Запрос облегчённого статуса учёта без настроек, правил и разбивки по приложениям.
/// Используется агентом для периодического опроса службы. Доступен обычным пользователям.
/// </summary>
public sealed record StatusSummaryRequest : IpcRequest
{
    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;

    // Статус опрашивается агентом периодически; успешный ответ не пишем на уровне Information.
    [JsonIgnore]
    public override bool LogSuccessfulExecution => false;
}
