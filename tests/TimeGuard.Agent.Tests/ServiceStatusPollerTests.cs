using TimeGuard.Agent;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent.Tests;

public sealed class ServiceStatusPollerTests
{
    private static (
        ServiceStatusPoller Poller,
        FakeAgentServiceClient Service,
        FixedAgentTimeProvider Time) Create(
        TimeSpan? interval = null,
        WarningTracker? tracker = null)
    {
        var service = new FakeAgentServiceClient();
        var time = new FixedAgentTimeProvider();
        var options = new AgentOptions
        {
            StatusPollInterval = interval ?? TimeSpan.FromSeconds(3),
        };
        var poller = new ServiceStatusPoller(service, tracker, options, time);
        return (poller, service, time);
    }

    [Fact]
    public async Task Tick_polls_status_and_emits_warning_for_reached_threshold()
    {
        var (poller, service, _) = Create();
        service.SummaryHandler = _ => Task.FromResult(
            AgentTestData.OkSummary(remainingMs: 9 * 60_000L));

        var result = await poller.TickAsync();

        Assert.True(result.Attempted);
        Assert.True(result.Succeeded);
        Assert.Equal(1, service.SummaryCalls);
        Assert.NotNull(result.Status);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(10, warning.ThresholdMinutes);
        Assert.Equal(new DateOnly(2026, 12, 26), warning.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(9), warning.Remaining);
        Assert.Equal(TimeSpan.FromMinutes(180), warning.Limit);
    }

    [Fact]
    public async Task Tick_skips_polling_before_interval()
    {
        var (poller, service, time) = Create(interval: TimeSpan.FromSeconds(3));

        var first = await poller.TickAsync();
        time.UtcNow += TimeSpan.FromMilliseconds(2_999);
        var skipped = await poller.TickAsync();
        time.UtcNow += TimeSpan.FromMilliseconds(1);
        var second = await poller.TickAsync();

        Assert.True(first.Attempted);
        Assert.True(second.Attempted);
        Assert.False(skipped.Attempted);
        Assert.Null(skipped.Response);
        Assert.Null(skipped.Status);
        Assert.Empty(skipped.Warnings);
        Assert.Equal(2, service.SummaryCalls);
    }

    [Fact]
    public async Task Tick_tracks_thresholds_once_per_day_and_resets_on_new_day()
    {
        var (poller, service, time) = Create();
        var day = "2026-12-26";
        var remainingMs = 9 * 60_000L;
        service.SummaryHandler = _ => Task.FromResult(
            AgentTestData.OkSummary(logicalDay: day, remainingMs: remainingMs));

        var first = await poller.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(3);
        remainingMs = 4 * 60_000L;
        var second = await poller.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(3);
        remainingMs = 30_000;
        var third = await poller.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(3);
        var repeated = await poller.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(3);
        day = "2026-12-27";
        remainingMs = 9 * 60_000L;
        var nextDay = await poller.TickAsync();

        Assert.Equal([10], first.Warnings.Select(w => w.ThresholdMinutes));
        Assert.Equal([5], second.Warnings.Select(w => w.ThresholdMinutes));
        Assert.Equal([1], third.Warnings.Select(w => w.ThresholdMinutes));
        Assert.Empty(repeated.Warnings);
        var warning = Assert.Single(nextDay.Warnings);
        Assert.Equal(10, warning.ThresholdMinutes);
        Assert.Equal(new DateOnly(2026, 12, 27), warning.LogicalDay);
    }

    [Fact]
    public async Task Tick_resets_warnings_after_limit_increase()
    {
        var (poller, service, time) = Create();
        long limitMs = 180 * 60_000L;
        long remainingMs = 9 * 60_000L;
        service.SummaryHandler = _ => Task.FromResult(
            AgentTestData.OkSummary(limitMs: limitMs, remainingMs: remainingMs));

        var first = await poller.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(3);
        limitMs = 195 * 60_000L;
        remainingMs = 24 * 60_000L;
        var increased = await poller.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(3);
        remainingMs = 9 * 60_000L;
        var repeated = await poller.TickAsync();

        Assert.Equal([10], first.Warnings.Select(w => w.ThresholdMinutes));
        Assert.Empty(increased.Warnings);
        Assert.Equal([10], repeated.Warnings.Select(w => w.ThresholdMinutes));
    }

    [Fact]
    public async Task Tick_does_not_emit_warnings_when_thresholds_disabled()
    {
        var (poller, service, _) = Create();
        service.SummaryHandler = _ => Task.FromResult(
            AgentTestData.OkSummary(remainingMs: 30_000, thresholds: []));

        var result = await poller.TickAsync();

        Assert.True(result.Succeeded);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Tick_returns_non_success_response_without_error()
    {
        var (poller, service, _) = Create();
        service.SummaryHandler = _ => Task.FromResult(
            IpcResponse.Error("access-denied", "Нет доступа"));

        var result = await poller.TickAsync();

        Assert.True(result.Attempted);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Response);
        Assert.Null(result.Status);
        Assert.Null(result.Error);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Tick_returns_error_for_null_response()
    {
        var (poller, service, _) = Create();
        service.SummaryHandler = _ => Task.FromResult<IpcResponse>(null!);

        var result = await poller.TickAsync();

        Assert.False(result.Succeeded);
        Assert.Null(result.Response);
        Assert.IsType<InvalidOperationException>(result.Error);
    }

    [Fact]
    public async Task Tick_returns_error_when_success_response_has_no_status()
    {
        var (poller, service, _) = Create();
        service.SummaryHandler = _ => Task.FromResult(IpcResponse.Accepted());

        var result = await poller.TickAsync();

        Assert.True(result.Attempted);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Response);
        Assert.Null(result.Status);
        Assert.IsType<InvalidDataException>(result.Error);
    }

    [Fact]
    public async Task Tick_returns_error_for_invalid_logical_day()
    {
        var (poller, service, _) = Create();
        service.SummaryHandler = _ => Task.FromResult(
            AgentTestData.OkSummary(logicalDay: "not-a-day"));

        var result = await poller.TickAsync();

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Response);
        Assert.NotNull(result.Status);
        Assert.IsType<InvalidDataException>(result.Error);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Tick_returns_error_for_invalid_thresholds_from_service()
    {
        var (poller, service, _) = Create();
        service.SummaryHandler = _ => Task.FromResult(
            AgentTestData.OkSummary(thresholds: [0, 5, 1]));

        var result = await poller.TickAsync();

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Response);
        Assert.NotNull(result.Status);
        Assert.IsType<ArgumentOutOfRangeException>(result.Error);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Tick_returns_transport_error_and_retries_after_interval()
    {
        var (poller, service, time) = Create(interval: TimeSpan.FromSeconds(3));
        var attempts = 0;
        service.SummaryHandler = _ =>
        {
            attempts++;
            return attempts == 1
                ? Task.FromException<IpcResponse>(new IOException("pipe unavailable"))
                : Task.FromResult(AgentTestData.OkSummary(thresholds: []));
        };

        var failed = await poller.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(3);
        var succeeded = await poller.TickAsync();

        Assert.False(failed.Succeeded);
        Assert.IsType<IOException>(failed.Error);
        Assert.Null(failed.Response);
        Assert.True(succeeded.Succeeded);
        Assert.Equal(2, service.SummaryCalls);
    }

    [Fact]
    public async Task Tick_propagates_cancellation()
    {
        var (poller, service, _) = Create();
        using var cts = new CancellationTokenSource();
        service.SummaryHandler = token =>
        {
            cts.Cancel();
            return Task.FromException<IpcResponse>(new OperationCanceledException(token));
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => poller.TickAsync(cts.Token));
    }
}
