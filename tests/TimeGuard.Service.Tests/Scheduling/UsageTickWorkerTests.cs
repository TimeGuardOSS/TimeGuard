using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Scheduling;
using TimeGuard.Service.Tests.Enforcement;

namespace TimeGuard.Service.Tests.Scheduling;

public sealed class UsageTickWorkerTests
{
    private const string Forbidden = @"C:\Games\forbidden.exe";

    [Fact]
    public async Task Tick_failure_is_logged_and_next_tick_still_runs()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
            settings.AppRules.Add(AppRule.CreatePath(Forbidden, AppStatus.Forbidden)));
        var calls = 0;
        var closeSignal = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Processes.Handler = _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                throw new InvalidOperationException("snapshot failed");
            }

            return [new RunningProcess(100, 1, 1, Forbidden, harness.Time.UtcNow.AddMinutes(-5), null, @"TESTPC\Child")];
        };
        harness.Closer.Handler = pid =>
        {
            closeSignal.TrySetResult(pid);
            return new WindowCloseResult(1, 1, 0);
        };
        var logger = new RecordingLogger<UsageTickWorker>();
        var worker = new UsageTickWorker(
            harness.Processor,
            new SchedulingOptions { TickInterval = TimeSpan.FromMilliseconds(10) },
            TimeProvider.System,
            logger);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            var pid = await closeSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(100, pid);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.True(calls >= 2);
        Assert.Contains(logger.Entries, entry =>
            entry.Level == LogLevel.Error
            && entry.Message.Contains("Ошибка на тике")
            && entry.Exception is InvalidOperationException);
        Assert.Single(logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("Слежение запущено"));
        Assert.Single(logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("Слежение остановлено"));
    }
}
