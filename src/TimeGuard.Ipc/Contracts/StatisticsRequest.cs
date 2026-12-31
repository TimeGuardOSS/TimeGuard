using System.Text.Json.Serialization;
using TimeGuard.Core;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Запрос статистики расхода за логические дни, заканчивающиеся сегодняшним.</summary>
public sealed record StatisticsRequest : IpcRequest
{
    /// <summary>Число логических дней, включая сегодняшний (по умолчанию 7).</summary>
    public int Days { get; init; } = UsageStatistics.DefaultDays;

    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;
}
