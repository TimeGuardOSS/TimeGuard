using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Tests;

public sealed class CliApplicationTests
{
    [Fact]
    public async Task NoArgs_ReturnsUsageErrorAndPrintsHelp()
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client);

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("Не указана команда.", result.Error);
        Assert.Contains("Команды:", result.Error);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task Help_PrintsGeneralHelp()
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, "help");

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Empty(result.Error);
        Assert.Contains("Использование:", result.Output);
        Assert.Contains("status", result.Output);
        Assert.Contains("set-limit <день> <минуты>", result.Output);
        Assert.Contains("add-unlimited", result.Output);
        Assert.Contains("add-forbidden", result.Output);
        Assert.Contains("set-pin <новый PIN>", result.Output);
        Assert.Contains("grant-extra-time", result.Output);
        Assert.Contains("agent-probe", result.Output);
        Assert.Contains("--pin <PIN>", result.Output);
        Assert.Contains("Коды возврата:", result.Output);
        Assert.Empty(client.Requests);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public async Task HelpFlags_PrintGeneralHelp(string flag)
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, flag);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Contains("TimeGuardCli", result.Output);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task HelpForCommand_PrintsCommandUsage()
    {
        var client = new FakeIpcClient();

        var byHelp = await CliTestHarness.RunAsync(client, "help", "set-pin");
        var byFlag = await CliTestHarness.RunAsync(client, "set-limit", "--help");
        var byShortFlag = await CliTestHarness.RunAsync(client, "status", "-h");

        Assert.Equal(CliExitCodes.Success, byHelp.ExitCode);
        Assert.Contains("TimeGuardCli set-pin <новый PIN> [--current <текущий PIN>]", byHelp.Output);
        Assert.Equal(CliExitCodes.Success, byFlag.ExitCode);
        Assert.Contains("TimeGuardCli set-limit <день> <минуты>", byFlag.Output);
        Assert.Equal(CliExitCodes.Success, byShortFlag.ExitCode);
        Assert.Contains("TimeGuardCli status", byShortFlag.Output);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task UnknownCommand_ReturnsUsageError()
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, "nope");

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.Contains("Неизвестная команда: «nope».", result.Error);
        Assert.Contains("TimeGuardCli help", result.Error);
        Assert.Empty(result.Output);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task UnknownHelpCommand_ReturnsUsageError()
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, "help", "nope");

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.Contains("Неизвестная команда: «nope».", result.Error);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task Status_SendsRequestAndPrintsFormattedStatus()
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, "status");

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Empty(result.Error);
        var request = Assert.IsType<StatusRequest>(Assert.Single(client.Requests));
        Assert.Equal(IpcProtocol.Version, request.ProtocolVersion);
        Assert.Contains("Логический день: 2026-12-21", result.Output);
        Assert.Contains("Лимит с бонусом: 3 ч 15 мин", result.Output);
        Assert.Contains("Пн: 180 мин", result.Output);
        Assert.Contains("[безлимит] C:\\WINDOWS\\EXPLORER.EXE", result.Output);
    }

    [Fact]
    public async Task ServiceError_ReturnsServiceErrorCodeWithoutStatusOutput()
    {
        var client = new FakeIpcClient
        {
            Responder = _ => IpcResponse.Error(
                IpcErrorCodes.PinRequired,
                "Для этой операции требуется PIN."),
        };

        var result = await CliTestHarness.RunAsync(client, "set-limit", "monday", "90");

        Assert.Equal(CliExitCodes.ServiceError, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("pin-required", result.Error);
        Assert.Contains("Для этой операции требуется PIN.", result.Error);
        Assert.Contains("--pin <PIN>", result.Error);
        Assert.Single(client.Requests);
    }

    [Fact]
    public async Task ServiceError_PinLocked_DoesNotSuggestPinParameter()
    {
        var client = new FakeIpcClient
        {
            Responder = _ => IpcResponse.Error(
                IpcErrorCodes.PinLocked,
                "Слишком много неудачных попыток ввода PIN. Повторите через 300 с."),
        };

        var result = await CliTestHarness.RunAsync(
            client,
            "grant-extra-time",
            "--pin",
            "1234");

        Assert.Equal(CliExitCodes.ServiceError, result.ExitCode);
        Assert.Contains("[pin-locked]", result.Error);
        Assert.Contains("300", result.Error);
        Assert.DoesNotContain("--pin <PIN>", result.Error);
    }

    [Theory]
    [InlineData(typeof(TimeoutException), "не отвечает")]
    [InlineData(typeof(IOException), "Не удалось связаться")]
    [InlineData(typeof(UnauthorizedAccessException), "Нет доступа")]
    [InlineData(typeof(InvalidDataException), "некорректный ответ")]
    public async Task TransportFailure_ReturnsServiceUnavailable(
        Type exceptionType,
        string expectedMessagePart)
    {
        var exception = (Exception)Activator.CreateInstance(exceptionType, "тестовая ошибка")!;
        var client = new FakeIpcClient { ExceptionToThrow = exception };

        var result = await CliTestHarness.RunAsync(client, "status");

        Assert.Equal(CliExitCodes.ServiceUnavailable, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains(expectedMessagePart, result.Error);
        Assert.DoesNotContain("   at ", result.Error);
    }

    [Fact]
    public async Task PinOption_IsPassedToProtectedRequestAndNotPrinted()
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(
            client,
            "grant-extra-time",
            "--pin=987654");

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var request = Assert.IsType<GrantExtraTimeRequest>(Assert.Single(client.Requests));
        Assert.Equal("987654", request.Pin);
        Assert.Equal(GrantExtraTimeRequest.DefaultMinutes, request.Minutes);
        Assert.DoesNotContain("987654", result.Output);
        Assert.DoesNotContain("987654", result.Error);
    }

    [Fact]
    public async Task PinOption_SpaceSyntaxWorksBeforeAndAfterArguments()
    {
        var client = new FakeIpcClient();

        var first = await CliTestHarness.RunAsync(
            client,
            "set-limit",
            "monday",
            "60",
            "--pin",
            "2468");
        var second = await CliTestHarness.RunAsync(
            client,
            "set-limit",
            "--pin",
            "1357",
            "tuesday",
            "30");

        Assert.Equal(CliExitCodes.Success, first.ExitCode);
        Assert.Equal(CliExitCodes.Success, second.ExitCode);
        Assert.Equal("2468", Assert.IsType<SetLimitRequest>(client.Requests[0]).Pin);
        var secondRequest = Assert.IsType<SetLimitRequest>(client.Requests[1]);
        Assert.Equal("1357", secondRequest.Pin);
        Assert.Equal(DayOfWeek.Tuesday, secondRequest.Day);
        Assert.Equal(30, secondRequest.Minutes);
    }

    [Fact]
    public async Task PinOption_DuplicateOrMissingValue_ReturnsUsageError()
    {
        var client = new FakeIpcClient();

        var duplicate = await CliTestHarness.RunAsync(
            client,
            "status",
            "--pin",
            "1111",
            "--pin",
            "2222");
        var missing = await CliTestHarness.RunAsync(client, "status", "--pin");
        var empty = await CliTestHarness.RunAsync(client, "status", "--pin=");
        var nextOption = await CliTestHarness.RunAsync(
            client,
            "grant-extra-time",
            "--pin",
            "--help");

        Assert.Equal(CliExitCodes.UsageError, duplicate.ExitCode);
        Assert.Contains("несколько раз", duplicate.Error);
        Assert.Equal(CliExitCodes.UsageError, missing.ExitCode);
        Assert.Contains("требует значение", missing.Error);
        Assert.Equal(CliExitCodes.UsageError, empty.ExitCode);
        Assert.Contains("требует значение", empty.Error);
        Assert.Equal(CliExitCodes.Success, nextOption.ExitCode);
        Assert.Contains("TimeGuardCli grant-extra-time", nextOption.Output);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task CommandUsageError_PrintsUsageAndHint()
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(client, "set-limit", "monday");

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("Ошибка:", result.Error);
        Assert.Contains("Использование: TimeGuardCli set-limit <день> <минуты>", result.Error);
        Assert.Contains("Справка: TimeGuardCli help set-limit", result.Error);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task UnknownOption_ReturnsUsageError()
    {
        var client = new FakeIpcClient();

        var result = await CliTestHarness.RunAsync(
            client,
            "set-limit",
            "monday",
            "90",
            "--unknown",
            "value");

        Assert.Equal(CliExitCodes.UsageError, result.ExitCode);
        Assert.Contains("Неизвестный параметр: «--unknown».", result.Error);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task UnexpectedException_ReturnsInternalError()
    {
        var client = new FakeIpcClient
        {
            ExceptionToThrow = new InvalidOperationException("unexpected"),
        };

        var result = await CliTestHarness.RunAsync(client, "status");

        Assert.Equal(CliExitCodes.InternalError, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("Внутренняя ошибка TimeGuardCli", result.Error);
        Assert.Contains("unexpected", result.Error);
    }
}
