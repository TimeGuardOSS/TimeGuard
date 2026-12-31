using Microsoft.Extensions.Logging;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Updates;

public sealed class UpdateCheckWorkerTests
{
    [Fact]
    public async Task Worker_runs_automatic_check_on_start_then_manual_check_and_stops_cleanly()
    {
        using var harness = new UpdateTestHarness();
        harness.Client.Result = new UpdateReleaseLookup();
        var logger = new RecordingLogger<UpdateCheckWorker>();
        var worker = new UpdateCheckWorker(harness.Service, logger);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await UpdateTestHarness.WaitUntilAsync(
                () => harness.Client.Calls >= 1,
                "automatic check on start");
            await UpdateTestHarness.WaitUntilAsync(
                () => harness.Service.GetSnapshot().Status == UpdateCheckStatus.UpToDate,
                "automatic check completion");
            Assert.Equal(1, harness.Client.Calls);

            harness.Service.RequestManualCheck();
            await UpdateTestHarness.WaitUntilAsync(
                () => harness.Client.Calls >= 2,
                "manual check after wake signal");
            await UpdateTestHarness.WaitUntilAsync(
                () => harness.Service.GetSnapshot().Status == UpdateCheckStatus.UpToDate,
                "manual check completion");
            Assert.Equal(2, harness.Client.Calls);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Contains(logger.Entries, entry =>
            entry.Message.Contains("Update check worker started", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, entry =>
            entry.Message.Contains("Update check worker stopped", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task Worker_stays_idle_when_auto_check_is_disabled_and_stops_cleanly()
    {
        using var harness = new UpdateTestHarness(autoCheck: false);
        var logger = new RecordingLogger<UpdateCheckWorker>();
        var worker = new UpdateCheckWorker(harness.Service, logger);

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        Assert.Equal(0, harness.Client.Calls);
        Assert.Equal(UpdateCheckStatus.Idle, harness.Service.GetSnapshot().Status);

        await worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(logger.Entries, entry =>
            entry.Message.Contains("Update check worker stopped", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }
}
