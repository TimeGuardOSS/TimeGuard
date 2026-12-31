using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Client;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Framing;
using TimeGuard.Ipc.Serialization;
using TimeGuard.Service.Hosting;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Security;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Updates;
using TimeGuard.Service.Tests.Updates;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class IpcServerIntegrationTests
{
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

    private static FixedTimeProvider MondayTime() =>
        new() { Now = new DateTimeOffset(Monday10, TimeSpan.Zero) };

    [Fact]
    public async Task Child_can_read_status_with_default_settings_and_accounting()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Child };
        var options = NewOptions(out var pipeName, identity, MondayTime());

        using var host = ServiceHostFactory.CreateHost([], paths, options);
        await host.StartAsync();
        try
        {
            var client = new IpcPipeClient(pipeName);
            var response = await client.SendAsync(new StatusRequest());

            Assert.True(response.Success, response.ErrorMessage);
            Assert.Null(response.ErrorCode);
            Assert.Equal(IpcProtocol.Version, response.ProtocolVersion);
            Assert.NotNull(response.Status);

            var settings = response.Status.Settings;
            Assert.Equal(TimeGuardSettings.DefaultResetHour, settings.ResetHour);
            Assert.Equal(TimeGuardSettings.DefaultSystemRoot, settings.SystemRoot);
            Assert.Equal(7, settings.DailyLimitMinutes.Count);
            Assert.All(settings.DailyLimitMinutes.Values, minutes =>
                Assert.Equal(TimeGuardSettings.DefaultDailyLimitMinutes, minutes));
            Assert.Equal(DefaultAppRules.Create().Count, settings.AppRules.Count);
            Assert.Contains(settings.AppRules, rule =>
                rule.Path == @"C:\WINDOWS\EXPLORER.EXE" && rule.Status == AppStatus.Unlimited);

            var accounting = response.Status.Accounting;
            Assert.Equal("2026-12-21", accounting.LogicalDay);
            Assert.Equal(TimeSpan.FromMinutes(180).TotalMilliseconds, accounting.LimitMs);
            Assert.Equal(0, accounting.BonusMs);
            Assert.Equal(0, accounting.SpentMs);
            Assert.Equal(accounting.LimitMs, accounting.RemainingMs);
            Assert.False(accounting.IsExhausted);
            Assert.False(accounting.ClockRollbackDetected);
            Assert.Empty(accounting.SpentByAppMs);
            Assert.Equal(1, identity.ResolveCalls);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Child_can_read_lightweight_status_summary_without_full_settings()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Child };
        var options = NewOptions(out var pipeName, identity, MondayTime());

        using var host = ServiceHostFactory.CreateHost([], paths, options);
        await host.StartAsync();
        try
        {
            var client = new IpcPipeClient(pipeName);
            var response = await client.SendAsync(new StatusSummaryRequest());

            Assert.True(response.Success, response.ErrorMessage);
            Assert.Null(response.Status);
            Assert.NotNull(response.StatusSummary);
            var accounting = response.StatusSummary.Accounting;
            Assert.Equal("2026-12-21", accounting.LogicalDay);
            Assert.Equal(TimeSpan.FromMinutes(180).TotalMilliseconds, accounting.LimitMs);
            Assert.Equal(0, accounting.BonusMs);
            Assert.Equal(0, accounting.SpentMs);
            Assert.Equal(accounting.LimitMs, accounting.RemainingMs);
            Assert.False(accounting.IsExhausted);
            Assert.Equal([10, 5, 1], response.StatusSummary.WarningThresholdMinutes);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Child_cannot_change_settings_or_grant_extra_time()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Child };
        var options = NewOptions(out var pipeName, identity, MondayTime());

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                var client = new IpcPipeClient(pipeName);
                IpcRequest[] deniedRequests =
                [
                    new SetLimitRequest { Day = DayOfWeek.Monday, Minutes = 90 },
                    new SetResetHourRequest { ResetHour = 6 },
                    new AddRuleRequest { Status = AppStatus.Forbidden, Path = @"C:\Games\bad.exe" },
                    new RemoveRuleRequest { Path = @"C:\Windows\explorer.exe" },
                    new GrantExtraTimeRequest(),
                    new UpdateStatusRequest(),
                    new CheckForUpdatesRequest(),
                    new SetUpdateAutoCheckRequest { Enabled = false },
                ];

                foreach (var request in deniedRequests)
                {
                    var response = await client.SendAsync(request);
                    Assert.False(response.Success);
                    Assert.Equal(IpcErrorCodes.AccessDenied, response.ErrorCode);
                    Assert.Null(response.Status);
                    Assert.Null(response.UpdateStatus);
                }

                var status = await client.SendAsync(new StatusRequest());
                Assert.True(status.Success);
                Assert.Equal(TimeGuardSettings.DefaultResetHour, status.Status!.Settings.ResetHour);
                Assert.Equal(
                    TimeGuardSettings.DefaultDailyLimitMinutes,
                    status.Status.Settings.DailyLimitMinutes[DayOfWeek.Monday]);
                Assert.Equal(DefaultAppRules.Create().Count, status.Status.Settings.AppRules.Count);
                Assert.Equal(0, status.Status.Accounting.BonusMs);
            }
            finally
            {
                await host.StopAsync();
            }
        }

        var savedSettings = new SettingsStore(paths).LoadOrCreate().Value;
        Assert.Equal(TimeGuardSettings.DefaultResetHour, savedSettings.ResetHour);
        Assert.Equal(
            TimeGuardSettings.DefaultDailyLimitMinutes,
            savedSettings.GetLimitMinutes(DayOfWeek.Monday));
        Assert.Equal(DefaultAppRules.Create().Count, savedSettings.AppRules.Count);
        var savedState = new StateStore(paths).LoadOrCreate().Value;
        Assert.Equal(0, savedState.BonusMs);
    }

    [Fact]
    public async Task Admin_commands_update_status_persist_and_survive_restart()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Admin };
        var options = NewOptions(out var pipeName, identity, MondayTime());
        const int defaultRuleCount = 13;

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                var client = new IpcPipeClient(pipeName);

                var limitResponse = await client.SendAsync(
                    new SetLimitRequest { Day = DayOfWeek.Monday, Minutes = 90 });
                Assert.True(limitResponse.Success, limitResponse.ErrorMessage);
                Assert.Equal(90, limitResponse.Status!.Settings.DailyLimitMinutes[DayOfWeek.Monday]);
                Assert.Equal(TimeSpan.FromMinutes(90).TotalMilliseconds, limitResponse.Status.Accounting.LimitMs);
                Assert.Equal(TimeSpan.FromMinutes(90).TotalMilliseconds, limitResponse.Status.Accounting.RemainingMs);

                var resetResponse = await client.SendAsync(new SetResetHourRequest { ResetHour = 6 });
                Assert.True(resetResponse.Success, resetResponse.ErrorMessage);
                Assert.Equal(6, resetResponse.Status!.Settings.ResetHour);
                Assert.Equal("2026-12-21", resetResponse.Status.Accounting.LogicalDay);

                var pathRuleResponse = await client.SendAsync(new AddRuleRequest
                {
                    Status = AppStatus.Forbidden,
                    Path = @"C:\Games\bad.exe",
                });
                Assert.True(pathRuleResponse.Success, pathRuleResponse.ErrorMessage);
                Assert.Equal(defaultRuleCount + 1, pathRuleResponse.Status!.Settings.AppRules.Count);
                Assert.Contains(pathRuleResponse.Status.Settings.AppRules, rule =>
                    rule.Path == @"C:\GAMES\BAD.EXE" && rule.Status == AppStatus.Forbidden);

                var replacedRuleResponse = await client.SendAsync(new AddRuleRequest
                {
                    Status = AppStatus.Unlimited,
                    Path = @"C:\Games\bad.exe",
                });
                Assert.True(replacedRuleResponse.Success, replacedRuleResponse.ErrorMessage);
                Assert.Equal(defaultRuleCount + 1, replacedRuleResponse.Status!.Settings.AppRules.Count);
                var replaced = Assert.Single(replacedRuleResponse.Status.Settings.AppRules, rule =>
                    rule.Path == @"C:\GAMES\BAD.EXE");
                Assert.Equal(AppStatus.Unlimited, replaced.Status);

                var hash = new string('A', Sha256Hash.HexLength);
                var hashRuleResponse = await client.SendAsync(new AddRuleRequest
                {
                    Status = AppStatus.Forbidden,
                    Sha256 = hash,
                });
                Assert.True(hashRuleResponse.Success, hashRuleResponse.ErrorMessage);
                Assert.Equal(defaultRuleCount + 2, hashRuleResponse.Status!.Settings.AppRules.Count);
                Assert.Contains(hashRuleResponse.Status.Settings.AppRules, rule =>
                    rule.Sha256 == new string('a', Sha256Hash.HexLength) && rule.Status == AppStatus.Forbidden);

                var bonus15Response = await client.SendAsync(new GrantExtraTimeRequest());
                Assert.True(bonus15Response.Success, bonus15Response.ErrorMessage);
                Assert.Equal(TimeSpan.FromMinutes(15).TotalMilliseconds, bonus15Response.Status!.Accounting.BonusMs);
                Assert.Equal(TimeSpan.FromMinutes(105).TotalMilliseconds, bonus15Response.Status.Accounting.LimitMs);
                Assert.Equal(
                    TimeSpan.FromMinutes(105).TotalMilliseconds,
                    bonus15Response.Status.Accounting.RemainingMs);

                var bonus30Response = await client.SendAsync(new GrantExtraTimeRequest { Minutes = 30 });
                Assert.True(bonus30Response.Success, bonus30Response.ErrorMessage);
                Assert.Equal(TimeSpan.FromMinutes(45).TotalMilliseconds, bonus30Response.Status!.Accounting.BonusMs);
                Assert.Equal(TimeSpan.FromMinutes(135).TotalMilliseconds, bonus30Response.Status.Accounting.LimitMs);

                var removeHashResponse = await client.SendAsync(new RemoveRuleRequest { Sha256 = hash });
                Assert.True(removeHashResponse.Success, removeHashResponse.ErrorMessage);
                Assert.Equal(defaultRuleCount + 1, removeHashResponse.Status!.Settings.AppRules.Count);
                Assert.DoesNotContain(removeHashResponse.Status.Settings.AppRules, rule =>
                    rule.Sha256 is not null);

                var removePathResponse = await client.SendAsync(
                    new RemoveRuleRequest { Path = @"C:\Games\bad.exe" });
                Assert.True(removePathResponse.Success, removePathResponse.ErrorMessage);
                Assert.Equal(defaultRuleCount, removePathResponse.Status!.Settings.AppRules.Count);
                Assert.DoesNotContain(removePathResponse.Status.Settings.AppRules, rule =>
                    rule.Path == @"C:\GAMES\BAD.EXE");

                IpcRequest[] invalidRequests =
                [
                    new AddRuleRequest
                    {
                        Status = AppStatus.Normal,
                        Path = @"C:\Games\bad.exe",
                        ChildInheritance = ChildInheritanceMode.AllDescendants,
                    },
                    new AddRuleRequest { Status = AppStatus.Forbidden },
                    new AddRuleRequest { Status = AppStatus.Forbidden, Sha256 = "not-a-hash" },
                    new RemoveRuleRequest { Path = @"C:\Games\not-found.exe" },
                    new SetLimitRequest { Day = DayOfWeek.Monday, Minutes = 1441 },
                    new SetResetHourRequest { ResetHour = 24 },
                    new GrantExtraTimeRequest { Minutes = 0 },
                    new GrantExtraTimeRequest { Minutes = 1441 },
                ];

                foreach (var request in invalidRequests)
                {
                    var response = await client.SendAsync(request);
                    Assert.False(response.Success);
                    Assert.Equal(IpcErrorCodes.InvalidRequest, response.ErrorCode);
                    Assert.Null(response.Status);
                }

                var afterInvalid = await client.SendAsync(new StatusRequest());
                Assert.True(afterInvalid.Success);
                Assert.Equal(6, afterInvalid.Status!.Settings.ResetHour);
                Assert.Equal(90, afterInvalid.Status.Settings.DailyLimitMinutes[DayOfWeek.Monday]);
                Assert.Equal(defaultRuleCount, afterInvalid.Status.Settings.AppRules.Count);
                Assert.Equal(TimeSpan.FromMinutes(45).TotalMilliseconds, afterInvalid.Status.Accounting.BonusMs);
                Assert.Equal(TimeSpan.FromMinutes(135).TotalMilliseconds, afterInvalid.Status.Accounting.LimitMs);
            }
            finally
            {
                await host.StopAsync();
            }
        }

        var savedSettings = new SettingsStore(paths).LoadOrCreate().Value;
        Assert.Equal(6, savedSettings.ResetHour);
        Assert.Equal(90, savedSettings.GetLimitMinutes(DayOfWeek.Monday));
        Assert.Equal(defaultRuleCount, savedSettings.AppRules.Count);
        var savedState = new StateStore(paths).LoadOrCreate().Value;
        Assert.Equal("2026-12-21", savedState.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(45).TotalMilliseconds, savedState.BonusMs);
        Assert.Equal(0, savedState.SpentMs);

        var restartedIdentity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Admin };
        var restartedOptions = NewOptions(out var restartedPipe, restartedIdentity, MondayTime());
        using (var restarted = ServiceHostFactory.CreateHost([], paths, restartedOptions))
        {
            await restarted.StartAsync();
            try
            {
                var response = await new IpcPipeClient(restartedPipe).SendAsync(new StatusRequest());
                Assert.True(response.Success, response.ErrorMessage);
                Assert.Equal(6, response.Status!.Settings.ResetHour);
                Assert.Equal(90, response.Status.Settings.DailyLimitMinutes[DayOfWeek.Monday]);
                Assert.Equal(defaultRuleCount, response.Status.Settings.AppRules.Count);
                Assert.Equal(TimeSpan.FromMinutes(45).TotalMilliseconds, response.Status.Accounting.BonusMs);
                Assert.Equal(TimeSpan.FromMinutes(135).TotalMilliseconds, response.Status.Accounting.LimitMs);
            }
            finally
            {
                await restarted.StopAsync();
            }
        }
    }

    [Fact]
    public async Task Pin_protects_mutations_and_survives_change_and_restart()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Admin };
        var time = MondayTime();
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
                var initialStatus = await client.SendAsync(new StatusRequest());
                Assert.True(initialStatus.Success);
                Assert.False(initialStatus.Status!.Settings.HasPin);

                var setPin = await client.SendAsync(new SetPinRequest { NewPin = "4826" });
                Assert.True(setPin.Success, setPin.ErrorMessage);
                Assert.True(setPin.Status!.Settings.HasPin);

                var pinJson = await File.ReadAllTextAsync(paths.PinFilePath);
                Assert.DoesNotContain("4826", pinJson);
                Assert.Contains("\"salt\"", pinJson);
                Assert.Contains("\"hash\"", pinJson);
                Assert.Contains("\"iterations\"", pinJson);
                var responseJson = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeResponse(setPin));
                Assert.DoesNotContain("4826", responseJson);
                Assert.DoesNotContain("\"salt\"", responseJson);
                Assert.DoesNotContain("\"hash\"", responseJson);

                identity.Identity = FakeClientIdentityProvider.Child;
                var missingPin = await client.SendAsync(
                    new SetLimitRequest { Day = DayOfWeek.Monday, Minutes = 90 });
                Assert.Equal(IpcErrorCodes.PinRequired, missingPin.ErrorCode);

                var wrongPin = await client.SendAsync(
                    new SetLimitRequest { Day = DayOfWeek.Monday, Minutes = 90, Pin = "0000" });
                Assert.Equal(IpcErrorCodes.PinInvalid, wrongPin.ErrorCode);
                Assert.Contains("2", wrongPin.ErrorMessage);

                var withPin = await client.SendAsync(
                    new SetLimitRequest { Day = DayOfWeek.Monday, Minutes = 90, Pin = "4826" });
                Assert.True(withPin.Success, withPin.ErrorMessage);
                Assert.Equal(90, withPin.Status!.Settings.DailyLimitMinutes[DayOfWeek.Monday]);

                var extra = await client.SendAsync(new GrantExtraTimeRequest { Pin = "4826" });
                Assert.True(extra.Success, extra.ErrorMessage);
                Assert.Equal(TimeSpan.FromMinutes(15).TotalMilliseconds, extra.Status!.Accounting.BonusMs);

                for (var attempt = 0; attempt < 3; attempt++)
                {
                    var failed = await client.SendAsync(new GrantExtraTimeRequest { Pin = "0000" });
                    var expectedCode = attempt < 2 ? IpcErrorCodes.PinInvalid : IpcErrorCodes.PinLocked;
                    Assert.Equal(expectedCode, failed.ErrorCode);
                }

                var lockedCorrect = await client.SendAsync(new GrantExtraTimeRequest { Pin = "4826" });
                Assert.Equal(IpcErrorCodes.PinLocked, lockedCorrect.ErrorCode);
                Assert.Contains("120", lockedCorrect.ErrorMessage);

                identity.Identity = FakeClientIdentityProvider.Admin;
                var adminWithoutPin = await client.SendAsync(
                    new SetLimitRequest { Day = DayOfWeek.Tuesday, Minutes = 60 });
                Assert.True(adminWithoutPin.Success, adminWithoutPin.ErrorMessage);

                // Смена PIN во время блокировки тоже отклоняется.
                var lockedChange = await client.SendAsync(
                    new SetPinRequest { CurrentPin = "4826", NewPin = "1357" });
                Assert.Equal(IpcErrorCodes.PinLocked, lockedChange.ErrorCode);

                time.Now += TimeSpan.FromMinutes(2);
                identity.Identity = FakeClientIdentityProvider.Child;
                var afterLockout = await client.SendAsync(new GrantExtraTimeRequest { Pin = "4826" });
                Assert.True(afterLockout.Success, afterLockout.ErrorMessage);
                Assert.Equal(TimeSpan.FromMinutes(30).TotalMilliseconds, afterLockout.Status!.Accounting.BonusMs);

                var childSetPin = await client.SendAsync(
                    new SetPinRequest { CurrentPin = "4826", NewPin = "1357" });
                Assert.Equal(IpcErrorCodes.AccessDenied, childSetPin.ErrorCode);

                identity.Identity = FakeClientIdentityProvider.Admin;
                var invalidNewPin = await client.SendAsync(
                    new SetPinRequest { CurrentPin = "4826", NewPin = "12ab" });
                Assert.Equal(IpcErrorCodes.InvalidRequest, invalidNewPin.ErrorCode);

                var wrongCurrent = await client.SendAsync(
                    new SetPinRequest { CurrentPin = "0000", NewPin = "1357" });
                Assert.Equal(IpcErrorCodes.PinInvalid, wrongCurrent.ErrorCode);

                var changed = await client.SendAsync(
                    new SetPinRequest { CurrentPin = "4826", NewPin = "1357" });
                Assert.True(changed.Success, changed.ErrorMessage);
                Assert.True(changed.Status!.Settings.HasPin);

                identity.Identity = FakeClientIdentityProvider.Child;
                var oldPin = await client.SendAsync(new GrantExtraTimeRequest { Pin = "4826" });
                Assert.Equal(IpcErrorCodes.PinInvalid, oldPin.ErrorCode);
                var newPin = await client.SendAsync(new GrantExtraTimeRequest { Pin = "1357" });
                Assert.True(newPin.Success, newPin.ErrorMessage);
                Assert.Equal(TimeSpan.FromMinutes(45).TotalMilliseconds, newPin.Status!.Accounting.BonusMs);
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
                Assert.True(status.Success);
                Assert.True(status.Status!.Settings.HasPin);
                Assert.Equal(90, status.Status.Settings.DailyLimitMinutes[DayOfWeek.Monday]);
                Assert.Equal(60, status.Status.Settings.DailyLimitMinutes[DayOfWeek.Tuesday]);
                Assert.Equal(TimeSpan.FromMinutes(45).TotalMilliseconds, status.Status.Accounting.BonusMs);

                var extra = await client.SendAsync(new GrantExtraTimeRequest { Pin = "1357" });
                Assert.True(extra.Success, extra.ErrorMessage);
                Assert.Equal(TimeSpan.FromMinutes(60).TotalMilliseconds, extra.Status!.Accounting.BonusMs);
            }
            finally
            {
                await restarted.StopAsync();
            }
        }

        var logFile = Assert.Single(Directory.GetFiles(paths.LogsDirectory, "timeguard-*.log"));
        var log = await File.ReadAllTextAsync(logFile);
        Assert.DoesNotContain("4826", log);
        Assert.DoesNotContain("1357", log);
    }

    [Fact]
    public async Task Server_reports_protocol_mismatch_invalid_json_and_unauthenticated_clients()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Child };
        var options = NewOptions(out var pipeName, identity, MondayTime());

        using var host = ServiceHostFactory.CreateHost([], paths, options);
        await host.StartAsync();
        try
        {
            var client = new IpcPipeClient(pipeName);

            var mismatch = await client.SendAsync(
                new StatusRequest { ProtocolVersion = IpcProtocol.Version + 1 });
            Assert.False(mismatch.Success);
            Assert.Equal(IpcErrorCodes.ProtocolMismatch, mismatch.ErrorCode);

            var unknown = await SendRawAsync(
                pipeName,
                Encoding.UTF8.GetBytes("""{"command":"unknown"}"""));
            Assert.False(unknown.Success);
            Assert.Equal(IpcErrorCodes.InvalidRequest, unknown.ErrorCode);

            var malformed = await SendRawAsync(pipeName, Encoding.UTF8.GetBytes("not json"));
            Assert.False(malformed.Success);
            Assert.Equal(IpcErrorCodes.InvalidRequest, malformed.ErrorCode);

            // Нулевая длина кадра: сервер отвечает ошибкой формата и закрывает соединение.
            await using (var pipe = new NamedPipeClientStream(
                             ".",
                             pipeName,
                             PipeDirection.InOut,
                             PipeOptions.Asynchronous))
            {
                await pipe.ConnectAsync(5000);
                var header = new byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(header, 0);
                await pipe.WriteAsync(header);
                await pipe.FlushAsync();
                var payload = await PipeMessageFraming.ReadAsync(pipe);
                Assert.NotNull(payload);
                var response = IpcMessageSerializer.DeserializeResponse(payload);
                Assert.False(response.Success);
                Assert.Equal(IpcErrorCodes.InvalidRequest, response.ErrorCode);
            }

            identity.Identity = FakeClientIdentityProvider.Child with { Sid = null };
            var anonymous = await client.SendAsync(new StatusRequest());
            Assert.False(anonymous.Success);
            Assert.Equal(IpcErrorCodes.AccessDenied, anonymous.ErrorCode);
            Assert.Null(anonymous.Status);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Server_handles_sequential_and_parallel_status_requests()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Child };
        var options = NewOptions(out var pipeName, identity, MondayTime());

        using var host = ServiceHostFactory.CreateHost([], paths, options);
        await host.StartAsync();
        try
        {
            var client = new IpcPipeClient(pipeName);
            for (var i = 0; i < 25; i++)
            {
                var response = await client.SendAsync(new StatusRequest());
                Assert.True(response.Success, response.ErrorMessage);
                Assert.Equal(0, response.Status!.Accounting.BonusMs);
            }

            var parallel = Enumerable.Range(0, 8)
                .Select(_ => Task.Run(() => new IpcPipeClient(pipeName).SendAsync(new StatusRequest())))
                .ToArray();
            var responses = await Task.WhenAll(parallel);
            Assert.All(responses, response =>
            {
                Assert.True(response.Success);
                Assert.Equal("2026-12-21", response.Status!.Accounting.LogicalDay);
            });
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Persistent_client_reuses_connection_and_reconnects_after_service_restart()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Child };
        var options = NewOptions(out var pipeName, identity, MondayTime());
        var backoffTime = new FixedTimeProvider
        {
            Now = new DateTimeOffset(Monday10, TimeSpan.Zero),
        };
        await using var client = new IpcPersistentClient(
            pipeName,
            new IpcPersistentClientOptions
            {
                ConnectTimeoutMs = 1000,
                ReconnectInitialDelay = TimeSpan.FromSeconds(1),
                ReconnectMaxDelay = TimeSpan.FromSeconds(30),
                TimeProvider = backoffTime,
            });

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                var status = await client.SendAsync(new StatusRequest());
                Assert.True(status.Success, status.ErrorMessage);
                var telemetry = await client.SendAsync(new AgentTelemetryRequest
                {
                    ForegroundPath = @"C:\Games\game.exe",
                    ScreenLocked = false,
                });
                Assert.True(telemetry.Success, telemetry.ErrorMessage);
                Assert.Equal(1, identity.ResolveCalls);
            }
            finally
            {
                await host.StopAsync();
            }
        }

        var dropFailure = await Record.ExceptionAsync(() => client.SendAsync(new StatusRequest()));
        Assert.NotNull(dropFailure);
        Assert.True(
            dropFailure is IOException or ObjectDisposedException or InvalidDataException,
            dropFailure.ToString());

        var restartedOptions = new ServiceHostOptions
        {
            PipeName = pipeName,
            ClientIdentityProvider = identity,
            TimeProvider = MondayTime(),
            EnableAgentSupervisor = false,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
        };
        using (var restarted = ServiceHostFactory.CreateHost([], paths, restartedOptions))
        {
            await restarted.StartAsync();
            try
            {
                backoffTime.Now += TimeSpan.FromMilliseconds(500);
                await Assert.ThrowsAsync<IOException>(() => client.SendAsync(new StatusRequest()));
                Assert.Equal(1, identity.ResolveCalls);

                backoffTime.Now += TimeSpan.FromMilliseconds(500);
                var response = await client.SendAsync(new StatusRequest());
                Assert.True(response.Success, response.ErrorMessage);
                Assert.Equal(2, identity.ResolveCalls);
            }
            finally
            {
                await restarted.StopAsync();
            }
        }
    }

    [Fact]
    public async Task Server_stop_completes_with_active_idle_client()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Child };
        var options = NewOptions(out var pipeName, identity, MondayTime());

        using var host = ServiceHostFactory.CreateHost([], paths, options);
        await host.StartAsync();
        await using var idleClient = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        await idleClient.ConnectAsync(5000);

        await host.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Admin_update_commands_report_status_toggle_setting_and_trigger_manual_check()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var settings = TimeGuardSettings.CreateDefault();
        settings.AutoCheckForUpdates = false;
        new SettingsStore(paths).Save(settings);
        var identity = new FakeClientIdentityProvider { Identity = FakeClientIdentityProvider.Admin };
        var time = MondayTime();
        var pipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N");
        var gate = new TaskCompletionSource<UpdateReleaseLookup>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var clientFake = new FakeUpdateReleaseClient
        {
            Handler = (_, _) => gate.Task,
        };
        var options = new ServiceHostOptions
        {
            PipeName = pipeName,
            ClientIdentityProvider = identity,
            TimeProvider = time,
            EnableAgentSupervisor = false,
            UpdateReleaseClient = clientFake,
        };

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                var client = new IpcPipeClient(pipeName);

                var initial = await client.SendAsync(new UpdateStatusRequest());
                Assert.True(initial.Success, initial.ErrorMessage);
                var initialStatus = Assert.IsType<IpcUpdateStatusSnapshot>(initial.UpdateStatus);
                Assert.Equal(ServiceVersion.Current.ToString(), initialStatus.CurrentVersion);
                Assert.Equal(UpdateCheckStatus.Idle, initialStatus.Status);
                Assert.False(initialStatus.AutoCheckEnabled);
                Assert.Null(initialStatus.LatestVersion);
                Assert.Null(initialStatus.LastError);
                Assert.Equal(0, clientFake.Calls);

                var check = await client.SendAsync(new CheckForUpdatesRequest());
                Assert.True(check.Success, check.ErrorMessage);
                Assert.Equal(UpdateCheckStatus.Checking, check.UpdateStatus!.Status);

                await clientFake.WaitForCallsAsync(1);
                var during = await client.SendAsync(new UpdateStatusRequest());
                Assert.True(during.Success, during.ErrorMessage);
                Assert.Equal(UpdateCheckStatus.Checking, during.UpdateStatus!.Status);

                gate.SetResult(new UpdateReleaseLookup());
                var completed = await WaitForUpdateStatusAsync(
                    client,
                    snapshot => snapshot.Status == UpdateCheckStatus.UpToDate,
                    "UpToDate after manual check");
                Assert.Null(completed.LastError);
                Assert.Equal(ServiceVersion.Current.ToString(), completed.LatestVersion);
                Assert.Equal(1, clientFake.Calls);

                var disabled = await client.SendAsync(
                    new SetUpdateAutoCheckRequest { Enabled = false });
                Assert.True(disabled.Success, disabled.ErrorMessage);
                Assert.False(disabled.UpdateStatus!.AutoCheckEnabled);
                Assert.False(new SettingsStore(paths).LoadOrCreate().Value.AutoCheckForUpdates);

                var enabled = await client.SendAsync(
                    new SetUpdateAutoCheckRequest { Enabled = true });
                Assert.True(enabled.Success, enabled.ErrorMessage);
                Assert.True(enabled.UpdateStatus!.AutoCheckEnabled);
                Assert.True(new SettingsStore(paths).LoadOrCreate().Value.AutoCheckForUpdates);

                // The manual check already succeeded today, so enabling auto check does not trigger another request.
                await Task.Delay(150);
                Assert.Equal(1, clientFake.Calls);
            }
            finally
            {
                await host.StopAsync();
            }
        }
    }

    private static async Task<IpcUpdateStatusSnapshot> WaitForUpdateStatusAsync(
        IpcPipeClient client,
        Func<IpcUpdateStatusSnapshot, bool> predicate,
        string description)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var response = await client.SendAsync(new UpdateStatusRequest());
            Assert.True(response.Success, response.ErrorMessage);
            var snapshot = Assert.IsType<IpcUpdateStatusSnapshot>(response.UpdateStatus);
            if (predicate(snapshot))
            {
                return snapshot;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException($"Timed out waiting for update status: {description}");
            }

            await Task.Delay(20);
        }
    }

    private static async Task<IpcResponse> SendRawAsync(string pipeName, byte[] payload)
    {
        await using var pipe = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        await pipe.ConnectAsync(5000);
        await PipeMessageFraming.WriteAsync(pipe, payload);
        var responseBytes = await PipeMessageFraming.ReadAsync(pipe);
        Assert.NotNull(responseBytes);
        return IpcMessageSerializer.DeserializeResponse(responseBytes);
    }
}
