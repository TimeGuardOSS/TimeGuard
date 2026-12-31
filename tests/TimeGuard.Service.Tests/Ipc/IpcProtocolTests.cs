using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Framing;
using TimeGuard.Ipc.Serialization;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class IpcProtocolTests
{
    [Fact]
    public void Requests_roundtrip_with_command_discriminator()
    {
        var requests = new IpcRequest[]
        {
            new StatusRequest(),
            new StatusSummaryRequest(),
            new SetLimitRequest { Day = DayOfWeek.Monday, Minutes = 90 },
            new SetResetHourRequest { ResetHour = 6 },
            new AddRuleRequest { Status = AppStatus.Forbidden, Path = @"C:\Games\bad.exe" },
            new AddRuleRequest
            {
                Status = AppStatus.Unlimited,
                Path = @"C:\Apps\opencode.exe",
                ChildInheritance = ChildInheritanceMode.AllDescendants,
            },
            new RemoveRuleRequest { Sha256 = new string('a', 64), Status = AppStatus.Unlimited },
            new GrantExtraTimeRequest(),
            new GrantExtraTimeRequest { Minutes = 30 },
            new SetResetHourRequest { ResetHour = 6, Pin = "1234" },
            new SetPinRequest { CurrentPin = "1234", NewPin = "5678" },
            new AgentTelemetryRequest
            {
                ForegroundPath = @"C:\Games\game.exe",
                ForegroundSha256 = new string('a', 64),
                ScreenLocked = true,
            },
            new AgentTelemetryRequest { ScreenLocked = false },
            new VerifyPinRequest { Pin = "1234" },
            new StatisticsRequest(),
            new StatisticsRequest { Days = 3 },
            new ApplicationsRequest(),
        };

        foreach (var request in requests)
        {
            var bytes = IpcMessageSerializer.SerializeRequest(request);
            var json = Encoding.UTF8.GetString(bytes);
            Assert.Contains("\"command\":", json);
            Assert.Equal(request, IpcMessageSerializer.DeserializeRequest(bytes));
        }
    }

    [Fact]
    public void Add_rule_json_roundtrips_inheritance_mode_and_defaults_legacy_requests_to_none()
    {
        var request = new AddRuleRequest
        {
            Status = AppStatus.Unlimited,
            Path = @"C:\Apps\opencode.exe",
            ChildInheritance = ChildInheritanceMode.SameFolder,
        };
        var json = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(request));
        Assert.Contains("\"childInheritance\": \"SameFolder\"", json);
        var deserialized = Assert.IsType<AddRuleRequest>(
            IpcMessageSerializer.DeserializeRequest(Encoding.UTF8.GetBytes(json)));
        Assert.Equal(ChildInheritanceMode.SameFolder, deserialized.ChildInheritance);

        const string legacyJson = """
            {"command":"add-rule","protocolVersion":1,"path":"C:\\Apps\\old.exe","status":"Unlimited"}
            """;
        var legacy = Assert.IsType<AddRuleRequest>(
            IpcMessageSerializer.DeserializeRequest(Encoding.UTF8.GetBytes(legacyJson)));
        Assert.Equal(AppStatus.Unlimited, legacy.Status);
        Assert.Equal(ChildInheritanceMode.None, legacy.ChildInheritance);
    }

    [Fact]
    public void Request_json_uses_documented_command_names_and_defaults()
    {
        var statusJson = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(new StatusRequest()));
        Assert.Contains("\"command\": \"status\"", statusJson);
        Assert.Contains($"\"protocolVersion\": {IpcProtocol.Version}", statusJson);
        Assert.DoesNotContain("requiresAdministrator", statusJson);

        var summaryJson = Encoding.UTF8.GetString(
            IpcMessageSerializer.SerializeRequest(new StatusSummaryRequest()));
        Assert.Contains("\"command\": \"status-summary\"", summaryJson);
        Assert.DoesNotContain("accessLevel", summaryJson);
        Assert.DoesNotContain("logSuccessfulExecution", summaryJson);

        var setLimitJson = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(
            new SetLimitRequest { Day = DayOfWeek.Friday, Minutes = 45 }));
        Assert.Contains("\"command\": \"set-limit\"", setLimitJson);
        Assert.Contains("\"day\": \"Friday\"", setLimitJson);
        Assert.Contains("\"minutes\": 45", setLimitJson);
        Assert.DoesNotContain("\"pin\":", setLimitJson);
        Assert.DoesNotContain("accessLevel", setLimitJson);

        var pinJson = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(
            new GrantExtraTimeRequest { Pin = "1234" }));
        Assert.Contains("\"command\": \"grant-extra-time\"", pinJson);
        Assert.Contains("\"pin\": \"1234\"", pinJson);

        var setPinJson = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(
            new SetPinRequest { CurrentPin = "1234", NewPin = "5678" }));
        Assert.Contains("\"command\": \"set-pin\"", setPinJson);
        Assert.Contains("\"currentPin\": \"1234\"", setPinJson);
        Assert.Contains("\"newPin\": \"5678\"", setPinJson);

        var grant = (GrantExtraTimeRequest)IpcMessageSerializer.DeserializeRequest(
            IpcMessageSerializer.SerializeRequest(new GrantExtraTimeRequest()));
        Assert.Equal(GrantExtraTimeRequest.DefaultMinutes, grant.Minutes);
        Assert.Equal(15, grant.Minutes);
    }

    [Fact]
    public void Phase4_requests_serialize_with_command_names_and_access_levels()
    {
        var verifyJson = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(
            new VerifyPinRequest { Pin = "1234" }));
        Assert.Contains("\"command\": \"verify-pin\"", verifyJson);
        Assert.Contains("\"pin\": \"1234\"", verifyJson);
        Assert.DoesNotContain("accessLevel", verifyJson);

        var statistics = new StatisticsRequest();
        var statisticsJson = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(statistics));
        Assert.Contains("\"command\": \"statistics\"", statisticsJson);
        Assert.Contains("\"days\": 7", statisticsJson);
        Assert.DoesNotContain("accessLevel", statisticsJson);

        var applicationsJson = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(
            new ApplicationsRequest()));
        Assert.Contains("\"command\": \"applications\"", applicationsJson);
        Assert.DoesNotContain("accessLevel", applicationsJson);

        var thresholds = new SetWarningThresholdsRequest
        {
            Minutes = [15, 5, 1],
            Pin = "1234",
        };
        var thresholdsBytes = IpcMessageSerializer.SerializeRequest(thresholds);
        var thresholdsJson = Encoding.UTF8.GetString(thresholdsBytes);
        Assert.Contains("\"command\": \"set-warning-thresholds\"", thresholdsJson);
        Assert.Contains("\"minutes\":", thresholdsJson);
        Assert.Contains("15", thresholdsJson);
        Assert.Contains("\"pin\": \"1234\"", thresholdsJson);
        Assert.DoesNotContain("accessLevel", thresholdsJson);
        var deserialized = Assert.IsType<SetWarningThresholdsRequest>(
            IpcMessageSerializer.DeserializeRequest(thresholdsBytes));
        Assert.Equal([15, 5, 1], deserialized.Minutes);
        Assert.Equal("1234", deserialized.Pin);
        Assert.Equal(IpcAccessLevel.AdministratorOrPin, deserialized.AccessLevel);
    }

    [Fact]
    public void Agent_telemetry_request_roundtrips_without_pin_or_session_fields()
    {
        var request = new AgentTelemetryRequest
        {
            ForegroundPath = @"C:\Games\game.exe",
            ForegroundSha256 = new string('A', 64),
            ForegroundProcessId = 42,
            ScreenLocked = true,
        };

        var json = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(request));
        Assert.Contains("\"command\": \"agent-telemetry\"", json);
        Assert.Contains("\"foregroundPath\": \"C:\\\\Games\\\\game.exe\"", json);
        Assert.Contains("\"foregroundProcessId\": 42", json);
        Assert.Contains("\"screenLocked\": true", json);
        Assert.DoesNotContain("\"pin\":", json);
        Assert.DoesNotContain("\"sessionId\":", json);
        Assert.DoesNotContain("accessLevel", json);
        Assert.DoesNotContain("logSuccessfulExecution", json);

        var deserialized = Assert.IsType<AgentTelemetryRequest>(
            IpcMessageSerializer.DeserializeRequest(Encoding.UTF8.GetBytes(json)));
        Assert.Equal(request, deserialized);
        Assert.Equal(IpcAccessLevel.Authenticated, deserialized.AccessLevel);
        Assert.False(deserialized.LogSuccessfulExecution);
        Assert.False(new StatusRequest().LogSuccessfulExecution);
    }

    [Fact]
    public void Legacy_agent_telemetry_json_without_process_id_roundtrips_as_null()
    {
        const string json = """
            {"command":"agent-telemetry","foregroundPath":"C:\\Games\\game.exe","screenLocked":false}
            """;

        var deserialized = Assert.IsType<AgentTelemetryRequest>(
            IpcMessageSerializer.DeserializeRequest(Encoding.UTF8.GetBytes(json)));

        Assert.Equal(@"C:\Games\game.exe", deserialized.ForegroundPath);
        Assert.Null(deserialized.ForegroundProcessId);
        Assert.False(deserialized.ScreenLocked);
    }

    [Fact]
    public void Accepted_response_roundtrips_without_status()
    {
        var response = IpcMessageSerializer.DeserializeResponse(
            IpcMessageSerializer.SerializeResponse(IpcResponse.Accepted()));

        Assert.True(response.Success);
        Assert.Null(response.ErrorCode);
        Assert.Null(response.ErrorMessage);
        Assert.Null(response.Status);
        Assert.Equal(IpcProtocol.Version, response.ProtocolVersion);
    }

    [Fact]
    public void Request_access_levels_are_explicit()
    {
        Assert.Equal(IpcAccessLevel.Authenticated, new StatusRequest().AccessLevel);
        Assert.Equal(IpcAccessLevel.Authenticated, new StatusSummaryRequest().AccessLevel);
        Assert.False(new StatusSummaryRequest().LogSuccessfulExecution);
        Assert.Equal(IpcAccessLevel.Authenticated, new AgentTelemetryRequest().AccessLevel);
        Assert.Equal(
            IpcAccessLevel.AdministratorOrPin,
            new SetLimitRequest { Day = DayOfWeek.Monday, Minutes = 1 }.AccessLevel);
        Assert.Equal(
            IpcAccessLevel.AdministratorOrPin,
            new SetResetHourRequest { ResetHour = 4 }.AccessLevel);
        Assert.Equal(
            IpcAccessLevel.AdministratorOrPin,
            new AddRuleRequest { Status = AppStatus.Forbidden, Path = @"C:\a.exe" }.AccessLevel);
        Assert.Equal(
            IpcAccessLevel.AdministratorOrPin,
            new RemoveRuleRequest { Path = @"C:\a.exe" }.AccessLevel);
        Assert.Equal(IpcAccessLevel.AdministratorOrPin, new GrantExtraTimeRequest().AccessLevel);
        Assert.Equal(IpcAccessLevel.Administrator, new SetPinRequest { NewPin = "1234" }.AccessLevel);
        Assert.Equal(IpcAccessLevel.Authenticated, new VerifyPinRequest().AccessLevel);
        Assert.Equal(IpcAccessLevel.Authenticated, new StatisticsRequest().AccessLevel);
        Assert.Equal(IpcAccessLevel.Authenticated, new ApplicationsRequest().AccessLevel);
        Assert.Equal(
            IpcAccessLevel.AdministratorOrPin,
            new SetWarningThresholdsRequest { Minutes = [10, 5, 1] }.AccessLevel);
    }

    [Theory]
    [InlineData("""{"command":"unknown"}""")]
    [InlineData("""{}""")]
    [InlineData("not json")]
    public void Invalid_request_json_is_rejected(string json)
    {
        Assert.ThrowsAny<JsonException>(() =>
            IpcMessageSerializer.DeserializeRequest(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Request_without_required_property_is_rejected()
    {
        var json = Encoding.UTF8.GetBytes("""{"command":"set-limit","day":"Monday"}""");

        Assert.ThrowsAny<JsonException>(() => IpcMessageSerializer.DeserializeRequest(json));
    }

    [Fact]
    public void Response_roundtrips_status_snapshot()
    {
        var snapshot = new IpcStatusSnapshot
        {
            Settings = new IpcSettingsSnapshot
            {
                ResetHour = 5,
                SystemRoot = @"C:\Windows",
                DailyLimitMinutes = new Dictionary<DayOfWeek, int> { [DayOfWeek.Monday] = 90 },
                AppRules =
                [
                    new IpcRuleSnapshot { Path = @"C:\GAMES\BAD.EXE", Status = AppStatus.Forbidden },
                    new IpcRuleSnapshot { Sha256 = new string('b', 64), Status = AppStatus.Unlimited },
                ],
                WarningThresholdMinutes = [15, 5, 1],
                HasPin = true,
            },
            Accounting = new IpcAccountingSnapshot
            {
                LogicalDay = "2026-12-21",
                LimitMs = 5_400_000,
                BonusMs = 900_000,
                SpentMs = 300_000,
                RemainingMs = 5_100_000,
                IsExhausted = false,
                ClockRollbackDetected = true,
                SpentByAppMs = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 300_000 },
            },
        };

        var bytes = IpcMessageSerializer.SerializeResponse(IpcResponse.Ok(snapshot));
        var response = IpcMessageSerializer.DeserializeResponse(bytes);

        Assert.True(response.Success);
        Assert.Null(response.ErrorCode);
        Assert.Null(response.ErrorMessage);
        Assert.Equal(IpcProtocol.Version, response.ProtocolVersion);
        Assert.NotNull(response.Status);
        Assert.Equal(snapshot.Settings.ResetHour, response.Status.Settings.ResetHour);
        Assert.Equal(snapshot.Settings.SystemRoot, response.Status.Settings.SystemRoot);
        Assert.Equal(90, response.Status.Settings.DailyLimitMinutes[DayOfWeek.Monday]);
        Assert.Equal(2, response.Status.Settings.AppRules.Count);
        Assert.Equal(@"C:\GAMES\BAD.EXE", response.Status.Settings.AppRules[0].Path);
        Assert.Equal(AppStatus.Forbidden, response.Status.Settings.AppRules[0].Status);
        Assert.Equal(AppStatus.Unlimited, response.Status.Settings.AppRules[1].Status);
        Assert.Equal([15, 5, 1], response.Status.Settings.WarningThresholdMinutes);
        Assert.True(response.Status.Settings.HasPin);
        Assert.Equal("2026-12-21", response.Status.Accounting.LogicalDay);
        Assert.Equal(5_400_000, response.Status.Accounting.LimitMs);
        Assert.Equal(300_000, response.Status.Accounting.SpentMs);
        Assert.Equal(900_000, response.Status.Accounting.BonusMs);
        Assert.Equal(5_100_000, response.Status.Accounting.RemainingMs);
        Assert.False(response.Status.Accounting.IsExhausted);
        Assert.True(response.Status.Accounting.ClockRollbackDetected);
        Assert.Equal(300_000, response.Status.Accounting.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
    }

    [Fact]
    public void Response_roundtrips_lightweight_status_summary_without_settings_or_spent_by_app()
    {
        var summary = new IpcStatusSummarySnapshot
        {
            Accounting = new IpcAccountingSummarySnapshot
            {
                LogicalDay = "2026-12-21",
                LimitMs = 5_400_000,
                BonusMs = 900_000,
                SpentMs = 300_000,
                RemainingMs = 5_100_000,
                IsExhausted = false,
            },
            WarningThresholdMinutes = [15, 5, 1],
        };

        var bytes = IpcMessageSerializer.SerializeResponse(IpcResponse.OkSummary(summary));
        var json = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("\"settings\":", json);
        Assert.DoesNotContain("spentByAppMs", json);
        Assert.DoesNotContain("clockRollbackDetected", json);

        var response = IpcMessageSerializer.DeserializeResponse(bytes);

        Assert.True(response.Success);
        Assert.Null(response.Status);
        Assert.NotNull(response.StatusSummary);
        var accounting = response.StatusSummary.Accounting;
        Assert.Equal("2026-12-21", accounting.LogicalDay);
        Assert.Equal(5_400_000, accounting.LimitMs);
        Assert.Equal(900_000, accounting.BonusMs);
        Assert.Equal(300_000, accounting.SpentMs);
        Assert.Equal(5_100_000, accounting.RemainingMs);
        Assert.False(accounting.IsExhausted);
        Assert.Equal([15, 5, 1], response.StatusSummary.WarningThresholdMinutes);
    }

    [Fact]
    public void Response_roundtrips_statistics_snapshot()
    {
        var snapshot = new IpcStatisticsSnapshot
        {
            Today = new IpcDayUsageSnapshot
            {
                LogicalDay = "2026-12-21",
                LimitMs = 10_800_000,
                SpentMs = 120_000,
                RemainingMs = 10_680_000,
                IsExhausted = false,
                IsToday = true,
                SpentByAppMs = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 120_000 },
            },
            Days =
            [
                new IpcDayUsageSnapshot
                {
                    LogicalDay = "2026-12-20",
                    LimitMs = 10_800_000,
                    SpentMs = 0,
                    RemainingMs = 10_800_000,
                    IsToday = false,
                },
                new IpcDayUsageSnapshot
                {
                    LogicalDay = "2026-12-21",
                    LimitMs = 10_800_000,
                    SpentMs = 120_000,
                    RemainingMs = 10_680_000,
                    IsExhausted = false,
                    IsToday = true,
                    SpentByAppMs = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 120_000 },
                },
            ],
        };

        var response = IpcMessageSerializer.DeserializeResponse(
            IpcMessageSerializer.SerializeResponse(IpcResponse.OkStatistics(snapshot)));

        Assert.True(response.Success);
        Assert.Null(response.Status);
        Assert.Null(response.Applications);
        Assert.NotNull(response.Statistics);
        Assert.Equal(2, response.Statistics.Days.Count);
        Assert.Equal("2026-12-20", response.Statistics.Days[0].LogicalDay);
        Assert.Equal("2026-12-21", response.Statistics.Today.LogicalDay);
        Assert.Equal(120_000, response.Statistics.Today.SpentMs);
        Assert.Equal(10_680_000, response.Statistics.Today.RemainingMs);
        Assert.True(response.Statistics.Today.IsToday);
        Assert.Equal(120_000, response.Statistics.Today.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
    }

    [Fact]
    public void Response_roundtrips_applications_snapshot()
    {
        var seen = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var snapshot = new IpcApplicationsSnapshot
        {
            Items =
            [
                new IpcApplicationSnapshot
                {
                    Path = @"C:\GAMES\GAME.EXE",
                    Sha256 = new string('a', 64),
                    Status = AppStatus.Normal,
                    EffectiveStatus = AppStatus.Unlimited,
                    HasOwnRule = true,
                    ChildInheritance = ChildInheritanceMode.SameFolder,
                    InheritedFromPath = @"C:\TOOLS\OPENCODE\OPENCODE.EXE",
                    IsRunning = true,
                    LastSeenUtc = seen,
                },
                new IpcApplicationSnapshot
                {
                    Path = @"C:\GAMES\OLD.EXE",
                    Status = AppStatus.Normal,
                    IsRunning = false,
                },
            ],
        };

        var response = IpcMessageSerializer.DeserializeResponse(
            IpcMessageSerializer.SerializeResponse(IpcResponse.OkApplications(snapshot)));

        Assert.True(response.Success);
        Assert.Null(response.Status);
        Assert.Null(response.Statistics);
        Assert.NotNull(response.Applications);
        Assert.Equal(2, response.Applications.Items.Count);
        var first = response.Applications.Items[0];
        Assert.Equal(@"C:\GAMES\GAME.EXE", first.Path);
        Assert.Equal(new string('a', 64), first.Sha256);
        Assert.Equal(AppStatus.Normal, first.Status);
        Assert.Equal(AppStatus.Unlimited, first.EffectiveStatus);
        Assert.True(first.HasOwnRule);
        Assert.Equal(ChildInheritanceMode.SameFolder, first.ChildInheritance);
        Assert.Equal(@"C:\TOOLS\OPENCODE\OPENCODE.EXE", first.InheritedFromPath);
        Assert.True(first.IsRunning);
        Assert.Equal(seen, first.LastSeenUtc);
        var second = response.Applications.Items[1];
        Assert.Equal(AppStatus.Normal, second.Status);
        Assert.Equal(AppStatus.Normal, second.EffectiveStatus);
        Assert.False(second.HasOwnRule);
        Assert.Equal(ChildInheritanceMode.None, second.ChildInheritance);
        Assert.Null(second.InheritedFromPath);
        Assert.False(second.IsRunning);
        Assert.Null(second.LastSeenUtc);
    }

    [Fact]
    public void Legacy_applications_response_without_new_fields_uses_defaults()
    {
        const string json = """
            {
              "success": true,
              "applications": {
                "items": [
                  {
                    "path": "C:\\GAMES\\OLD.EXE",
                    "status": "Unlimited",
                    "isRunning": false
                  }
                ]
              }
            }
            """;

        var response = IpcMessageSerializer.DeserializeResponse(Encoding.UTF8.GetBytes(json));
        var item = Assert.Single(response.Applications!.Items);
        Assert.Equal(AppStatus.Unlimited, item.Status);
        Assert.Equal(AppStatus.Normal, item.EffectiveStatus);
        Assert.False(item.HasOwnRule);
        Assert.Equal(ChildInheritanceMode.None, item.ChildInheritance);
        Assert.Null(item.InheritedFromPath);
    }

    [Fact]
    public void Error_response_roundtrips()
    {
        var bytes = IpcMessageSerializer.SerializeResponse(
            IpcResponse.Error(IpcErrorCodes.AccessDenied, "Недостаточно прав"));
        var response = IpcMessageSerializer.DeserializeResponse(bytes);

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.AccessDenied, response.ErrorCode);
        Assert.Equal("Недостаточно прав", response.ErrorMessage);
        Assert.Null(response.Status);
    }

    [Fact]
    public void Empty_payloads_are_rejected()
    {
        Assert.ThrowsAny<JsonException>(() => IpcMessageSerializer.DeserializeRequest(ReadOnlySpan<byte>.Empty));
        Assert.ThrowsAny<JsonException>(() => IpcMessageSerializer.DeserializeResponse(ReadOnlySpan<byte>.Empty));
    }
}

public sealed class PipeMessageFramingTests
{
    [Fact]
    public async Task Write_then_read_roundtrips_payload()
    {
        var payload = Encoding.UTF8.GetBytes("{\"hello\":\"world\"}");
        using var stream = new MemoryStream();

        await PipeMessageFraming.WriteAsync(stream, payload);
        stream.Position = 0;
        var read = await PipeMessageFraming.ReadAsync(stream);

        Assert.Equal(payload, read);
        Assert.Null(await PipeMessageFraming.ReadAsync(stream));
    }

    [Fact]
    public async Task Multiple_messages_are_framed_in_order()
    {
        using var stream = new MemoryStream();
        await PipeMessageFraming.WriteAsync(stream, new byte[] { 1, 2, 3 });
        await PipeMessageFraming.WriteAsync(stream, new byte[] { 4, 5 });

        stream.Position = 0;
        Assert.Equal(new byte[] { 1, 2, 3 }, await PipeMessageFraming.ReadAsync(stream));
        Assert.Equal(new byte[] { 4, 5 }, await PipeMessageFraming.ReadAsync(stream));
        Assert.Null(await PipeMessageFraming.ReadAsync(stream));
    }

    [Fact]
    public async Task Empty_stream_returns_null()
    {
        using var stream = new MemoryStream();

        Assert.Null(await PipeMessageFraming.ReadAsync(stream));
    }

    [Fact]
    public async Task Partial_header_or_payload_throws_end_of_stream()
    {
        using var oneByteHeader = new MemoryStream(new byte[] { 1 });
        await Assert.ThrowsAsync<EndOfStreamException>(() => PipeMessageFraming.ReadAsync(oneByteHeader));

        using var fullHeaderOnly = new MemoryStream();
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, 10);
        fullHeaderOnly.Write(header);
        fullHeaderOnly.Write(new byte[] { 1, 2, 3 });
        fullHeaderOnly.Position = 0;
        await Assert.ThrowsAsync<EndOfStreamException>(() => PipeMessageFraming.ReadAsync(fullHeaderOnly));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(IpcProtocol.MaxMessageBytes + 1)]
    public async Task Invalid_declared_length_is_rejected(int length)
    {
        using var stream = new MemoryStream();
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, length);
        stream.Write(header);
        stream.Position = 0;

        await Assert.ThrowsAsync<InvalidDataException>(() => PipeMessageFraming.ReadAsync(stream));
    }

    [Fact]
    public async Task Write_rejects_empty_or_too_large_payload()
    {
        using var stream = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            PipeMessageFraming.WriteAsync(stream, ReadOnlyMemory<byte>.Empty));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            PipeMessageFraming.WriteAsync(stream, new byte[IpcProtocol.MaxMessageBytes + 1]));
    }
}
