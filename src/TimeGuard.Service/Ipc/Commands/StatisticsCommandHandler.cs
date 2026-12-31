using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Возвращает статистику расхода за логические дни, заканчивающиеся сегодняшним.</summary>
public sealed class StatisticsCommandHandler : IIpcCommandHandler
{
    private readonly IRuntimeState _runtimeState;

    public StatisticsCommandHandler(IRuntimeState runtimeState)
    {
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
    }

    public Type RequestType => typeof(StatisticsRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        var statisticsRequest = (StatisticsRequest)request;

        if (statisticsRequest.Days is < 1 or > UsageStatistics.MaxDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                statisticsRequest.Days,
                $"Число дней статистики должно быть от 1 до {UsageStatistics.MaxDays}.");
        }

        var statistics = _runtimeState.GetUsageStatistics(statisticsRequest.Days);
        var days = statistics.Days.Select(ToSnapshot).ToList();
        return IpcResponse.OkStatistics(new IpcStatisticsSnapshot
        {
            Today = days[^1],
            Days = days,
        });
    }

    private static IpcDayUsageSnapshot ToSnapshot(UsageDaySummary day)
    {
        return new IpcDayUsageSnapshot
        {
            LogicalDay = LogicalDay.FormatKey(day.LogicalDay),
            LimitMs = day.LimitMs,
            SpentMs = day.SpentMs,
            RemainingMs = day.RemainingMs,
            IsExhausted = day.IsExhausted,
            IsToday = day.IsToday,
            SpentByAppMs = day.SpentByAppMs.ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.Ordinal),
            BonusDay = day.BonusDay,
            PausedMs = day.PausedMs,
        };
    }
}
