using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Interop;

namespace TimeGuard.Setup.Tests;

public sealed class ScServiceManagerTests
{
    private static ScServiceManager Create(FakeProcessRunner runner) =>
        new(
            runner,
            @"C:\Windows\System32\sc.exe",
            TimeSpan.FromMilliseconds(5),
            (_, _) => Task.Delay(5),
            new FakeLog());

    [Fact]
    public void Exists_ReturnsTrueFalseAndThrowsOnErrors()
    {
        var runner = new FakeProcessRunner();
        runner.Handler = (_, _) => new ProcessResult(0, "STATE : 4 RUNNING", "");
        Assert.True(Create(runner).Exists());

        runner.Handler = (_, _) => new ProcessResult(1060, "The specified service does not exist", "");
        Assert.False(Create(runner).Exists());

        runner.Handler = (_, _) => new ProcessResult(5, "", "Access is denied.");
        var ex = Assert.Throws<SetupOperationException>(() => Create(runner).Exists());
        Assert.Contains("sc query", ex.Message);
        Assert.Contains("кодом 5", ex.Message);
    }

    [Fact]
    public async Task Register_IssuesExpectedScCommandsInOrder()
    {
        var runner = new FakeProcessRunner();
        runner.Handler = (_, args) => args[0] == "query"
            ? new ProcessResult(1060, "", "The specified service does not exist")
            : new ProcessResult(0, "", "");
        var log = new FakeLog();
        var manager = Create(runner);
        var registration = new ServiceRegistration(
            "TimeGuard Service",
            "TimeGuard parental control service.",
            "\"C:\\Program Files\\TimeGuard\\TimeGuardSvc.exe\"");

        await manager.RegisterAsync(registration, log);

        Assert.Equal(6, runner.Calls.Count);
        Assert.Equal("C:\\Windows\\System32\\sc.exe", runner.Calls[0].FileName);
        Assert.Equal(["query", "TimeGuardSvc"], runner.Calls[0].Arguments);

        Assert.Equal(
            [
                "create", "TimeGuardSvc",
                "binPath=", "\"C:\\Program Files\\TimeGuard\\TimeGuardSvc.exe\"",
                "DisplayName=", "TimeGuard Service",
                "start=", "auto",
                "obj=", "LocalSystem",
            ],
            runner.Calls[1].Arguments);

        Assert.Equal(
            ["description", "TimeGuardSvc", "TimeGuard parental control service."],
            runner.Calls[2].Arguments);

        Assert.Equal(
            [
                "failure", "TimeGuardSvc", "reset=", "86400", "actions=",
                "restart/5000/restart/10000/restart/30000/restart/60000/restart/120000/restart/300000",
            ],
            runner.Calls[3].Arguments);

        Assert.Equal(["failureflag", "TimeGuardSvc", "1"], runner.Calls[4].Arguments);
        Assert.Equal(["sdset", "TimeGuardSvc", ScServiceManager.ServiceSddl], runner.Calls[5].Arguments);
        Assert.Equal(
            "restart/5000/restart/10000/restart/30000/restart/60000/restart/120000/restart/300000",
            ScServiceManager.ServiceRecoveryActions);
        Assert.Equal(
            "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)" +
            "(A;;CCLCSWLOCRRC;;;BU)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)",
            ScServiceManager.ServiceSddl);
        Assert.False(string.IsNullOrWhiteSpace(log.AllText));
    }

    [Fact]
    public async Task Register_ExistingService_ReconfiguresInPlaceWithoutCreate()
    {
        var runner = new FakeProcessRunner();
        runner.Handler = (_, args) => args[0] == "query"
            ? new ProcessResult(0, "STATE : 1 STOPPED", "")
            : new ProcessResult(0, "", "");
        var log = new FakeLog();
        var manager = Create(runner);
        var registration = new ServiceRegistration(
            "TimeGuard Service",
            "TimeGuard parental control service.",
            "\"C:\\Program Files\\TimeGuard\\TimeGuardSvc.exe\"");

        await manager.RegisterAsync(registration, log);

        Assert.Equal(6, runner.Calls.Count);
        Assert.Equal(["query", "TimeGuardSvc"], runner.Calls[0].Arguments);
        Assert.Equal(
            [
                "config", "TimeGuardSvc",
                "binPath=", "\"C:\\Program Files\\TimeGuard\\TimeGuardSvc.exe\"",
                "DisplayName=", "TimeGuard Service",
                "start=", "auto",
                "obj=", "LocalSystem",
            ],
            runner.Calls[1].Arguments);
        Assert.DoesNotContain(runner.Calls, call => call.Arguments[0] == "create");
        Assert.Equal(
            ["description", "TimeGuardSvc", "TimeGuard parental control service."],
            runner.Calls[2].Arguments);
        Assert.Equal(
            [
                "failure", "TimeGuardSvc", "reset=", "86400", "actions=",
                "restart/5000/restart/10000/restart/30000/restart/60000/restart/120000/restart/300000",
            ],
            runner.Calls[3].Arguments);
        Assert.Equal(["failureflag", "TimeGuardSvc", "1"], runner.Calls[4].Arguments);
        Assert.Equal(["sdset", "TimeGuardSvc", ScServiceManager.ServiceSddl], runner.Calls[5].Arguments);
        Assert.Contains("существующей службы", log.AllText);
    }

    [Fact]
    public async Task Register_ThrowsOnScFailure()
    {
        var runner = new FakeProcessRunner();
        runner.Handler = (_, args) => args[0] switch
        {
            "query" => new ProcessResult(1060, "", "The specified service does not exist"),
            "create" => new ProcessResult(5, "", "Access is denied."),
            _ => new ProcessResult(0, "", ""),
        };
        var manager = Create(runner);

        var ex = await Assert.ThrowsAsync<SetupOperationException>(() =>
            manager.RegisterAsync(new ServiceRegistration("n", "d", "\"p\""), new FakeLog()));
        Assert.Contains("sc create", ex.Message);
        Assert.Contains("Access is denied", ex.Message);
        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal("create", runner.Calls[1].Arguments[0]);
    }

    [Fact]
    public async Task Start_WaitsUntilRunning()
    {
        var runner = new FakeProcessRunner();
        var queries = 0;
        runner.Handler = (_, args) =>
        {
            if (args[0] == "start")
            {
                return new ProcessResult(0, "", "");
            }

            queries++;
            return queries == 1
                ? new ProcessResult(0, "STATE : 2 START_PENDING", "")
                : new ProcessResult(0, "STATE : 4 RUNNING", "");
        };

        await Create(runner).StartAsync(TimeSpan.FromSeconds(1), new FakeLog());

        Assert.Equal("start", runner.Calls[0].Arguments[0]);
        Assert.Equal(2, queries);
    }

    [Fact]
    public async Task Start_AlreadyRunningAndTimeout()
    {
        var runner = new FakeProcessRunner();
        runner.Handler = (_, args) => args[0] == "start"
            ? new ProcessResult(1056, "already running", "")
            : new ProcessResult(0, "STATE : 4 RUNNING", "");
        await Create(runner).StartAsync(TimeSpan.FromSeconds(1), new FakeLog());

        var timeoutRunner = new FakeProcessRunner();
        timeoutRunner.Handler = (_, args) => args[0] == "start"
            ? new ProcessResult(0, "", "")
            : new ProcessResult(0, "STATE : 2 START_PENDING", "");
        var ex = await Assert.ThrowsAsync<SetupOperationException>(() =>
            Create(timeoutRunner).StartAsync(TimeSpan.FromMilliseconds(20), new FakeLog()));
        Assert.Contains("Running", ex.Message);
        Assert.Contains("2", ex.Message);
    }

    [Fact]
    public async Task Stop_StopsRunningServiceAndWaitsStopped()
    {
        var runner = new FakeProcessRunner();
        var query = 0;
        runner.Handler = (_, args) =>
        {
            if (args[0] == "stop")
            {
                return new ProcessResult(0, "", "");
            }

            query++;
            return query switch
            {
                1 => new ProcessResult(0, "STATE : 4 RUNNING", ""),
                2 => new ProcessResult(0, "STATE : 3 STOP_PENDING", ""),
                _ => new ProcessResult(0, "STATE : 1 STOPPED", ""),
            };
        };

        await Create(runner).StopAsync(TimeSpan.FromSeconds(1), new FakeLog());

        Assert.Equal("stop", runner.Calls[1].Arguments[0]);
        Assert.Equal(4, runner.Calls.Count);
        Assert.Equal(3, query);
    }

    [Fact]
    public async Task Stop_AlreadyStopped_DoesNotCallScStop()
    {
        var runner = new FakeProcessRunner();
        runner.Handler = (_, _) => new ProcessResult(0, "STATE : 1 STOPPED", "");

        await Create(runner).StopAsync(TimeSpan.FromSeconds(1), new FakeLog());

        Assert.Single(runner.Calls);
        Assert.Equal("query", runner.Calls[0].Arguments[0]);
    }

    [Fact]
    public async Task Delete_WaitsForRemovalAndIgnoresMissingService()
    {
        var runner = new FakeProcessRunner();
        var query = 0;
        runner.Handler = (_, args) =>
        {
            if (args[0] == "delete")
            {
                return new ProcessResult(0, "", "");
            }

            query++;
            return query == 1
                ? new ProcessResult(0, "The specified service has been marked for deletion.", "")
                : new ProcessResult(1060, "The specified service does not exist", "");
        };

        await Create(runner).DeleteAsync(TimeSpan.FromSeconds(1), new FakeLog());

        Assert.Equal("delete", runner.Calls[0].Arguments[0]);
        Assert.Equal(3, runner.Calls.Count);

        var missing = new FakeProcessRunner();
        missing.Handler = (_, args) => args[0] == "delete"
            ? new ProcessResult(1060, "not found", "")
            : new ProcessResult(1060, "not found", "");
        await Create(missing).DeleteAsync(TimeSpan.FromSeconds(1), new FakeLog());
    }

    [Fact]
    public async Task Delete_TimeoutThrows()
    {
        var runner = new FakeProcessRunner();
        runner.Handler = (_, args) => args[0] == "delete"
            ? new ProcessResult(0, "", "")
            : new ProcessResult(0, "The specified service has been marked for deletion.", "");
        var ex = await Assert.ThrowsAsync<SetupOperationException>(() =>
            Create(runner).DeleteAsync(TimeSpan.FromMilliseconds(20), new FakeLog()));
        Assert.Contains("не удалена", ex.Message);
    }

    [Theory]
    [InlineData("STATE              : 4  RUNNING", 4)]
    [InlineData("СОСТОЯНИЕ          : 1  STOPPED", 1)]
    [InlineData("WIN32_EXIT_CODE    : 0  (0x0)\nSTATE : 3 STOP_PENDING", 3)]
    [InlineData("no state here", null)]
    public void ParseState_HandlesEnglishAndRussianOutput(string output, int? expected)
    {
        Assert.Equal(expected, ScServiceManager.ParseState(output));
    }
}
