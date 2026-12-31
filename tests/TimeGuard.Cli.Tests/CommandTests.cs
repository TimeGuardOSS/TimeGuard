using TimeGuard.Cli;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Tests;

public sealed class CommandTests
{
    [Theory]
    [InlineData("monday", DayOfWeek.Monday)]
    [InlineData("MON", DayOfWeek.Monday)]
    [InlineData("пн", DayOfWeek.Monday)]
    [InlineData("вторник", DayOfWeek.Tuesday)]
    [InlineData("wed", DayOfWeek.Wednesday)]
    [InlineData("чт", DayOfWeek.Thursday)]
    [InlineData("friday", DayOfWeek.Friday)]
    [InlineData("сб", DayOfWeek.Saturday)]
    [InlineData("sunday", DayOfWeek.Sunday)]
    [InlineData("ВС", DayOfWeek.Sunday)]
    public async Task SetLimit_ParsesDaysAndSendsRequest(
        string dayText,
        DayOfWeek expectedDay)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(
            client,
            "set-limit",
            dayText,
            "90",
            "--pin",
            "1234");

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Contains("Лимит сохранён.", result.Output);
        var request = Assert.IsType<SetLimitRequest>(Assert.Single(client.Requests));
        Assert.Equal(expectedDay, request.Day);
        Assert.Equal(90, request.Minutes);
        Assert.Equal("1234", request.Pin);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1440")]
    public async Task SetLimit_AcceptsBoundaryMinutes(string minutes)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, "set-limit", "monday", minutes);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var request = Assert.IsType<SetLimitRequest>(Assert.Single(client.Requests));
        Assert.Equal(int.Parse(minutes, System.Globalization.CultureInfo.InvariantCulture), request.Minutes);
    }

    [Theory]
    [InlineData("monday")]
    [InlineData("monday", "90", "extra")]
    [InlineData("funday", "90")]
    [InlineData("monday", "-1")]
    [InlineData("monday", "1441")]
    [InlineData("monday", "abc")]
    [InlineData("monday", "1.5")]
    public async Task SetLimit_InvalidArguments_ReturnUsageError(params string[] args)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, ["set-limit", .. args]);

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.NotEmpty(result.Error);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task SetResetHour_ParsesHourAndPin()
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(
            client,
            "set-reset-hour",
            "23",
            "--pin",
            "1234");

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Contains("Час сброса сохранён.", result.Output);
        var request = Assert.IsType<SetResetHourRequest>(Assert.Single(client.Requests));
        Assert.Equal(23, request.ResetHour);
        Assert.Equal("1234", request.Pin);
    }

    [Theory]
    [InlineData]
    [InlineData("24")]
    [InlineData("-1")]
    [InlineData("4.5")]
    [InlineData("4", "5")]
    public async Task SetResetHour_InvalidArguments_ReturnUsageError(params string[] args)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, ["set-reset-hour", .. args]);

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task AddRules_SendPathHashStatusAndPin()
    {
        var client = new FakeIpcClient();
        var hash = new string('a', Sha256Hash.HexLength);

        var unlimited = await CliTestHarness.RunAsync(
            client,
            "add-unlimited",
            @"C:\Games\game.exe",
            "--pin",
            "1234");
        var forbiddenByHash = await CliTestHarness.RunAsync(
            client,
            "add-forbidden",
            "--sha256",
            hash);
        var both = await CliTestHarness.RunAsync(
            client,
            "add-unlimited",
            @"C:\Games\both.exe",
            $"--sha256={hash.ToUpperInvariant()}");

        Assert.Equal(CliExitCodes.Success, unlimited.ExitCode);
        Assert.Contains("Правило «безлимит» сохранено.", unlimited.Output);
        var unlimitedRequest = Assert.IsType<AddRuleRequest>(client.Requests[0]);
        Assert.Equal(@"C:\Games\game.exe", unlimitedRequest.Path);
        Assert.Null(unlimitedRequest.Sha256);
        Assert.Equal(AppStatus.Unlimited, unlimitedRequest.Status);
        Assert.Equal("1234", unlimitedRequest.Pin);

        Assert.Equal(CliExitCodes.Success, forbiddenByHash.ExitCode);
        Assert.Contains("Правило «запрет» сохранено.", forbiddenByHash.Output);
        var forbiddenRequest = Assert.IsType<AddRuleRequest>(client.Requests[1]);
        Assert.Null(forbiddenRequest.Path);
        Assert.Equal(hash, forbiddenRequest.Sha256);
        Assert.Equal(AppStatus.Forbidden, forbiddenRequest.Status);
        Assert.Null(forbiddenRequest.Pin);

        Assert.Equal(CliExitCodes.Success, both.ExitCode);
        var bothRequest = Assert.IsType<AddRuleRequest>(client.Requests[2]);
        Assert.Equal(@"C:\Games\both.exe", bothRequest.Path);
        Assert.Equal(hash.ToUpperInvariant(), bothRequest.Sha256);
        Assert.Equal(AppStatus.Unlimited, bothRequest.Status);
    }

    [Theory]
    [InlineData("add-unlimited")]
    [InlineData("add-unlimited", "C:\\a.exe", "C:\\b.exe")]
    [InlineData("add-unlimited", "--sha256", "not-a-hash")]
    [InlineData("add-forbidden")]
    [InlineData("add-forbidden", "C:\\a.exe", "--unknown", "x")]
    public async Task AddRules_InvalidArguments_ReturnUsageError(params string[] args)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, args);

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task RemoveRule_ParsesPathHashAndStatus()
    {
        var client = new FakeIpcClient();
        var hash = new string('b', Sha256Hash.HexLength);

        var byPath = await CliTestHarness.RunAsync(
            client,
            "remove-rule",
            @"C:\Games\bad.exe",
            "--status",
            "forbidden",
            "--pin",
            "1234");
        var byHash = await CliTestHarness.RunAsync(
            client,
            "remove-rule",
            "--sha256",
            hash,
            "--status=безлимит");
        var both = await CliTestHarness.RunAsync(
            client,
            "remove-rule",
            @"C:\Games\bad.exe",
            "--sha256",
            hash);

        Assert.Equal(CliExitCodes.Success, byPath.ExitCode);
        Assert.Contains("Правило удалено.", byPath.Output);
        var pathRequest = Assert.IsType<RemoveRuleRequest>(client.Requests[0]);
        Assert.Equal(@"C:\Games\bad.exe", pathRequest.Path);
        Assert.Null(pathRequest.Sha256);
        Assert.Equal(AppStatus.Forbidden, pathRequest.Status);
        Assert.Equal("1234", pathRequest.Pin);

        Assert.Equal(CliExitCodes.Success, byHash.ExitCode);
        var hashRequest = Assert.IsType<RemoveRuleRequest>(client.Requests[1]);
        Assert.Null(hashRequest.Path);
        Assert.Equal(hash, hashRequest.Sha256);
        Assert.Equal(AppStatus.Unlimited, hashRequest.Status);
        Assert.Null(hashRequest.Pin);

        Assert.Equal(CliExitCodes.Success, both.ExitCode);
        var bothRequest = Assert.IsType<RemoveRuleRequest>(client.Requests[2]);
        Assert.Equal(@"C:\Games\bad.exe", bothRequest.Path);
        Assert.Equal(hash, bothRequest.Sha256);
        Assert.Null(bothRequest.Status);
    }

    [Theory]
    [InlineData("remove-rule")]
    [InlineData("remove-rule", "C:\\a.exe", "C:\\b.exe")]
    [InlineData("remove-rule", "C:\\a.exe", "--status", "unknown")]
    [InlineData("remove-rule", "--sha256", "bad")]
    [InlineData("remove-rule", "C:\\a.exe", "--sha256")]
    public async Task RemoveRule_InvalidArguments_ReturnUsageError(params string[] args)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, args);

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task GrantExtraTime_DefaultsTo15AndAcceptsCustomMinutes()
    {
        var client = new FakeIpcClient();

        var defaultResult = await CliTestHarness.RunAsync(client, "grant-extra-time");
        var customResult = await CliTestHarness.RunAsync(
            client,
            "grant-extra-time",
            "30",
            "--pin",
            "1234");

        Assert.Equal(CliExitCodes.Success, defaultResult.ExitCode);
        Assert.Contains("Начислено дополнительное время: 15 мин.", defaultResult.Output);
        var defaultRequest = Assert.IsType<GrantExtraTimeRequest>(client.Requests[0]);
        Assert.Equal(15, defaultRequest.Minutes);
        Assert.Null(defaultRequest.Pin);

        Assert.Equal(CliExitCodes.Success, customResult.ExitCode);
        Assert.Contains("Начислено дополнительное время: 30 мин.", customResult.Output);
        var customRequest = Assert.IsType<GrantExtraTimeRequest>(client.Requests[1]);
        Assert.Equal(30, customRequest.Minutes);
        Assert.Equal("1234", customRequest.Pin);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1441")]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("15", "extra")]
    public async Task GrantExtraTime_InvalidArguments_ReturnUsageError(params string[] args)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, ["grant-extra-time", .. args]);

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task SetPin_SendsNewPinAndOptionalCurrentPinWithoutLeakingThem()
    {
        var client = new FakeIpcClient
        {
            Responder = _ => IpcResponse.Ok(CliTestData.CreateStatus(hasPin: true)),
        };

        var initial = await CliTestHarness.RunAsync(client, "set-pin", "4826");
        var changed = await CliTestHarness.RunAsync(
            client,
            "set-pin",
            "1357",
            "--current",
            "4826");
        var changedWithEquals = await CliTestHarness.RunAsync(
            client,
            "set-pin",
            "--current=1357",
            "2468");

        Assert.Equal(CliExitCodes.Success, initial.ExitCode);
        Assert.Contains("PIN установлен.", initial.Output);
        Assert.Contains("PIN: задан", initial.Output);
        var initialRequest = Assert.IsType<SetPinRequest>(client.Requests[0]);
        Assert.Equal("4826", initialRequest.NewPin);
        Assert.Null(initialRequest.CurrentPin);

        Assert.Equal(CliExitCodes.Success, changed.ExitCode);
        Assert.Contains("PIN изменён.", changed.Output);
        var changedRequest = Assert.IsType<SetPinRequest>(client.Requests[1]);
        Assert.Equal("1357", changedRequest.NewPin);
        Assert.Equal("4826", changedRequest.CurrentPin);

        Assert.Equal(CliExitCodes.Success, changedWithEquals.ExitCode);
        var equalRequest = Assert.IsType<SetPinRequest>(client.Requests[2]);
        Assert.Equal("2468", equalRequest.NewPin);
        Assert.Equal("1357", equalRequest.CurrentPin);

        foreach (var pin in new[] { "4826", "1357", "2468" })
        {
            Assert.DoesNotContain(pin, initial.Output);
            Assert.DoesNotContain(pin, changed.Output);
            Assert.DoesNotContain(pin, initial.Error);
            Assert.DoesNotContain(pin, changed.Error);
        }
    }

    [Fact]
    public async Task AgentProbe_SendsTelemetryWithForegroundHashAndLockedFlag()
    {
        var client = new FakeIpcClient { Responder = _ => IpcResponse.Accepted() };
        var hash = new string('A', Sha256Hash.HexLength);

        var result = await CliTestHarness.RunAsync(
            client,
            "agent-probe",
            @"C:\Games\game.exe",
            "--sha256",
            hash,
            "--locked");

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Empty(result.Error);
        Assert.Contains("Телеметрия агента отправлена.", result.Output);
        var request = Assert.IsType<AgentTelemetryRequest>(Assert.Single(client.Requests));
        Assert.Equal(@"C:\Games\game.exe", request.ForegroundPath);
        Assert.Equal(hash.ToLowerInvariant(), request.ForegroundSha256);
        Assert.True(request.ScreenLocked);
        Assert.Equal(IpcAccessLevel.Authenticated, request.AccessLevel);
        Assert.False(request.LogSuccessfulExecution);
        Assert.DoesNotContain("PIN", result.Output);
    }

    [Fact]
    public async Task AgentProbe_DefaultsToNoForegroundAndUnlocked()
    {
        var client = new FakeIpcClient { Responder = _ => IpcResponse.Accepted() };

        var result = await CliTestHarness.RunAsync(client, "agent-probe");

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var request = Assert.IsType<AgentTelemetryRequest>(Assert.Single(client.Requests));
        Assert.Null(request.ForegroundPath);
        Assert.Null(request.ForegroundSha256);
        Assert.False(request.ScreenLocked);
    }

    [Fact]
    public async Task AgentProbe_AcceptedResponseWithoutStatusIsSuccessForProbeOnly()
    {
        var acceptedClient = new FakeIpcClient { Responder = _ => IpcResponse.Accepted() };
        var probe = await CliTestHarness.RunAsync(acceptedClient, "agent-probe");

        var statusClient = new FakeIpcClient { Responder = _ => IpcResponse.Accepted() };
        var status = await CliTestHarness.RunAsync(statusClient, "status");

        Assert.Equal(CliExitCodes.Success, probe.ExitCode);
        Assert.DoesNotContain("без снимка статуса", probe.Error);
        Assert.Equal(CliExitCodes.ServiceUnavailable, status.ExitCode);
        Assert.Contains("без снимка статуса", status.Error);
    }

    [Theory]
    [InlineData("agent-probe", "C:\\a.exe", "C:\\b.exe")]
    [InlineData("agent-probe", "--sha256", "not-a-hash")]
    [InlineData("agent-probe", "--sha256")]
    [InlineData("agent-probe", "--locked=true")]
    [InlineData("agent-probe", "--locked", "--locked")]
    [InlineData("agent-probe", "--unknown")]
    public async Task AgentProbe_InvalidArguments_ReturnUsageError(params string[] args)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, args);

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.NotEmpty(result.Error);
        Assert.Empty(client.Requests);
    }

    [Theory]
    [InlineData("set-pin")]
    [InlineData("set-pin", "4826", "extra")]
    [InlineData("set-pin", "4826", "--current")]
    [InlineData("set-pin", "4826", "--current=")]
    [InlineData("set-pin", "4826", "--pin", "0000")]
    public async Task SetPin_InvalidArguments_ReturnUsageError(params string[] args)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, args);

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.DoesNotContain("4826", result.Error);
        Assert.Empty(client.Requests);
    }
}
