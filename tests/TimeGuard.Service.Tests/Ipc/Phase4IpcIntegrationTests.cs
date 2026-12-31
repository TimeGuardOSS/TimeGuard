using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Client;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Hosting;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Security;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Tests.Updates;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class Phase4IpcIntegrationTests
{
    private static readonly DateTimeOffset Monday10Offset = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Monday10 = new(2026, 12, 21, 10, 0, 0);

    private static ServiceHostOptions NewOptions(
        out string pipeName,
        FakeClientIdentityProvider identity,
        TimeProvider time,
        PinOptions? pinOptions = null)
    {
        pipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N");
        return new ServiceHostOptions
        {
            PipeName = pipeName,
            ClientIdentityProvider = identity,
            TimeProvider = time,
            PinOptions = pinOptions,
            EnableAgentSupervisor = false,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
        };
    }

    [Fact]
    public async Task Statistics_applications_and_thresholds_work_over_ipc()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        new StateStore(paths).Save(new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            SpentMs = 120_000,
            SpentByAppMs = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 120_000 },
            LastObservedLocal = Monday10,
        });
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Admin };
        var time = new FixedTimeProvider { Now = Monday10Offset };
        var options = NewOptions(out var pipeName, identity, time);

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                var client = new IpcPipeClient(pipeName);
                var initial = await client.SendAsync(new StatusRequest());
                Assert.True(initial.Success, initial.ErrorMessage);
                Assert.Equal([10, 5, 1], initial.Status!.Settings.WarningThresholdMinutes);

                var statistics = await client.SendAsync(new StatisticsRequest());
                Assert.True(statistics.Success, statistics.ErrorMessage);
                Assert.Null(statistics.Status);
                Assert.Equal(7, statistics.Statistics!.Days.Count);
                Assert.Equal("2026-12-21", statistics.Statistics.Today.LogicalDay);
                Assert.Equal(120_000, statistics.Statistics.Today.SpentMs);
                Assert.Equal(
                    120_000,
                    statistics.Statistics.Today.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
                Assert.Equal("2026-12-15", statistics.Statistics.Days[0].LogicalDay);

                var threeDays = await client.SendAsync(new StatisticsRequest { Days = 3 });
                Assert.True(threeDays.Success, threeDays.ErrorMessage);
                Assert.Equal(3, threeDays.Statistics!.Days.Count);

                var invalidDays = await client.SendAsync(new StatisticsRequest { Days = 0 });
                Assert.False(invalidDays.Success);
                Assert.Equal(IpcErrorCodes.InvalidRequest, invalidDays.ErrorCode);

                var addRule = await client.SendAsync(new AddRuleRequest
                {
                    Status = AppStatus.Forbidden,
                    Path = @"C:\Games\bad.exe",
                });
                Assert.True(addRule.Success, addRule.ErrorMessage);

                identity.Identity = FakeClientIdentityProvider.Child;
                var telemetry = await client.SendAsync(new AgentTelemetryRequest
                {
                    ForegroundPath = "c:/games/./bad.exe",
                    ScreenLocked = false,
                });
                Assert.True(telemetry.Success, telemetry.ErrorMessage);

                var applications = await client.SendAsync(new ApplicationsRequest());
                Assert.True(applications.Success, applications.ErrorMessage);
                Assert.Null(applications.Status);
                Assert.Null(applications.Statistics);
                Assert.Equal(2, applications.Applications!.Items.Count);
                var bad = applications.Applications.Items[0];
                Assert.Equal(@"C:\GAMES\BAD.EXE", bad.Path);
                Assert.Equal(AppStatus.Forbidden, bad.Status);
                Assert.True(bad.IsRunning);
                Assert.Equal(Monday10Offset, bad.LastSeenUtc);
                var game = applications.Applications.Items[1];
                Assert.Equal(@"C:\GAMES\GAME.EXE", game.Path);
                Assert.Equal(AppStatus.Normal, game.Status);
                Assert.False(game.IsRunning);
                Assert.Null(game.LastSeenUtc);

                identity.Identity = FakeClientIdentityProvider.Admin;
                var thresholds = await client.SendAsync(
                    new SetWarningThresholdsRequest { Minutes = [15, 5, 1] });
                Assert.True(thresholds.Success, thresholds.ErrorMessage);
                Assert.Equal([15, 5, 1], thresholds.Status!.Settings.WarningThresholdMinutes);

                var invalidThresholds = await client.SendAsync(
                    new SetWarningThresholdsRequest { Minutes = [5, 10, 1] });
                Assert.False(invalidThresholds.Success);
                Assert.Equal(IpcErrorCodes.InvalidRequest, invalidThresholds.ErrorCode);

                var unchanged = await client.SendAsync(new StatusRequest());
                Assert.Equal([15, 5, 1], unchanged.Status!.Settings.WarningThresholdMinutes);

                var disabled = await client.SendAsync(
                    new SetWarningThresholdsRequest { Minutes = [] });
                Assert.True(disabled.Success, disabled.ErrorMessage);
                Assert.Empty(disabled.Status!.Settings.WarningThresholdMinutes);

                var finalThresholds = await client.SendAsync(
                    new SetWarningThresholdsRequest { Minutes = [20, 10, 5, 1] });
                Assert.True(finalThresholds.Success, finalThresholds.ErrorMessage);
                Assert.Equal([20, 10, 5, 1], finalThresholds.Status!.Settings.WarningThresholdMinutes);
            }
            finally
            {
                await host.StopAsync();
            }
        }

        var savedSettings = new SettingsStore(paths).LoadOrCreate().Value;
        Assert.Equal([20, 10, 5, 1], savedSettings.WarningThresholdMinutes);
    }

    [Fact]
    public async Task Verify_pin_and_warning_threshold_changes_respect_pin_and_lockout()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Admin };
        var time = new FixedTimeProvider { Now = Monday10Offset };
        var pinOptions = new PinOptions
        {
            Iterations = PinOptions.MinSupportedIterations,
            MaxFailedAttempts = 3,
            LockoutDuration = TimeSpan.FromMinutes(2),
        };
        var options = NewOptions(out var pipeName, identity, time, pinOptions);

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                var client = new IpcPipeClient(pipeName);

                identity.Identity = FakeClientIdentityProvider.Child;
                var noPin = await client.SendAsync(new VerifyPinRequest { Pin = "1234" });
                Assert.Equal(IpcErrorCodes.PinRequired, noPin.ErrorCode);

                identity.Identity = FakeClientIdentityProvider.Admin;
                var setPin = await client.SendAsync(new SetPinRequest { NewPin = "4826" });
                Assert.True(setPin.Success, setPin.ErrorMessage);
                Assert.True(setPin.Status!.Settings.HasPin);

                identity.Identity = FakeClientIdentityProvider.Child;
                var emptyNull = await client.SendAsync(new VerifyPinRequest { Pin = null });
                Assert.Equal(IpcErrorCodes.PinRequired, emptyNull.ErrorCode);
                var empty = await client.SendAsync(new VerifyPinRequest { Pin = "" });
                Assert.Equal(IpcErrorCodes.PinRequired, empty.ErrorCode);
                var spaces = await client.SendAsync(new VerifyPinRequest { Pin = "   " });
                Assert.Equal(IpcErrorCodes.PinRequired, spaces.ErrorCode);

                // Пустые попытки не расходуют лимит: одна неверная не блокирует.
                var wrong = await client.SendAsync(new VerifyPinRequest { Pin = "0000" });
                Assert.Equal(IpcErrorCodes.PinInvalid, wrong.ErrorCode);
                Assert.Contains("2", wrong.ErrorMessage);
                var correct = await client.SendAsync(new VerifyPinRequest { Pin = "4826" });
                Assert.True(correct.Success, correct.ErrorMessage);
                Assert.Null(correct.Status);
                Assert.Null(correct.Statistics);
                Assert.Null(correct.Applications);

                var wrong1 = await client.SendAsync(new VerifyPinRequest { Pin = "0000" });
                var wrong2 = await client.SendAsync(new VerifyPinRequest { Pin = "0000" });
                var wrong3 = await client.SendAsync(new VerifyPinRequest { Pin = "0000" });
                Assert.Equal(IpcErrorCodes.PinInvalid, wrong1.ErrorCode);
                Assert.Equal(IpcErrorCodes.PinInvalid, wrong2.ErrorCode);
                Assert.Equal(IpcErrorCodes.PinLocked, wrong3.ErrorCode);

                var lockedCorrect = await client.SendAsync(new VerifyPinRequest { Pin = "4826" });
                Assert.Equal(IpcErrorCodes.PinLocked, lockedCorrect.ErrorCode);
                Assert.Contains("120", lockedCorrect.ErrorMessage);

                time.Now += TimeSpan.FromMinutes(2);
                var afterLockout = await client.SendAsync(new VerifyPinRequest { Pin = "4826" });
                Assert.True(afterLockout.Success, afterLockout.ErrorMessage);

                var thresholdsWithoutPin = await client.SendAsync(
                    new SetWarningThresholdsRequest { Minutes = [15, 5] });
                Assert.Equal(IpcErrorCodes.PinRequired, thresholdsWithoutPin.ErrorCode);

                var thresholdsWithPin = await client.SendAsync(
                    new SetWarningThresholdsRequest { Minutes = [15, 5], Pin = "4826" });
                Assert.True(thresholdsWithPin.Success, thresholdsWithPin.ErrorMessage);
                Assert.Equal([15, 5], thresholdsWithPin.Status!.Settings.WarningThresholdMinutes);

                var invalidWithPin = await client.SendAsync(
                    new SetWarningThresholdsRequest { Minutes = [10, 10], Pin = "4826" });
                Assert.Equal(IpcErrorCodes.InvalidRequest, invalidWithPin.ErrorCode);

                var thresholdsWithoutPinAgain = await client.SendAsync(
                    new SetWarningThresholdsRequest { Minutes = [20, 10, 5, 1] });
                Assert.Equal(IpcErrorCodes.PinRequired, thresholdsWithoutPinAgain.ErrorCode);

                identity.Identity = FakeClientIdentityProvider.Admin;
                var adminSave = await client.SendAsync(
                    new SetWarningThresholdsRequest { Minutes = [20, 10, 5, 1] });
                Assert.True(adminSave.Success, adminSave.ErrorMessage);
                Assert.Equal([20, 10, 5, 1], adminSave.Status!.Settings.WarningThresholdMinutes);
            }
            finally
            {
                await host.StopAsync();
            }
        }

        var restartIdentity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Child };
        var restartOptions = NewOptions(out var restartedPipe, restartIdentity, time, pinOptions);
        using (var restarted = ServiceHostFactory.CreateHost([], paths, restartOptions))
        {
            await restarted.StartAsync();
            try
            {
                var client = new IpcPipeClient(restartedPipe);
                var status = await client.SendAsync(new StatusRequest());
                Assert.True(status.Success, status.ErrorMessage);
                Assert.Equal([20, 10, 5, 1], status.Status!.Settings.WarningThresholdMinutes);
                Assert.True(status.Status.Settings.HasPin);

                var verify = await client.SendAsync(new VerifyPinRequest { Pin = "4826" });
                Assert.True(verify.Success, verify.ErrorMessage);
            }
            finally
            {
                await restarted.StopAsync();
            }
        }
    }
}
