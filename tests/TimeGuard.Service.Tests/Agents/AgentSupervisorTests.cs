using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Agents;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Service.Tests.Monitoring;

namespace TimeGuard.Service.Tests.Agents;

public sealed class AgentSupervisorTests
{
    private const string AgentPath = @"C:\Program Files\TimeGuard\TimeGuard.App.exe";
    private static readonly UserSessionInfo Child = new(1, @"TESTPC\Child", false, true, "S-1-5-21-1001");
    private static readonly UserSessionInfo SecondChild = new(4, @"TESTPC\Child2", false, true, "S-1-5-21-1004");
    private static readonly UserSessionInfo Admin = new(2, @"TESTPC\Parent", true, true, "S-1-5-21-500");
    private static readonly UserSessionInfo DisconnectedChild = new(3, @"TESTPC\Child", false, false, "S-1-5-21-1003");
    private static readonly UserSessionInfo ServiceSession = new(0, @"TESTPC\Child", false, true, "S-1-5-21-1000");
    private static readonly UserSessionInfo BlankUser = new(5, "   ", false, true, "S-1-5-21-1005");

    private sealed class Harness
    {
        public FakeUserSessionProvider Sessions { get; } = new();

        public FakeProcessSnapshotProvider Processes { get; } = new();

        public FakeAgentProcessLauncher Launcher { get; } = new();

        public FakeAgentTelemetryStore Telemetry { get; } = new();

        public FakeProcessTerminator Terminator { get; } = new();

        public SupervisorTimeProvider Time { get; } = new();

        public RecordingLogger<AgentSupervisor> Logger { get; } = new();

        public AgentOptions Options { get; set; } = new()
        {
            ExecutablePath = AgentPath,
            CheckInterval = TimeSpan.FromSeconds(5),
            RestartDelay = TimeSpan.FromSeconds(5),
        };

        public AgentSupervisor CreateSupervisor(TimeProvider? timeProvider = null) =>
            new(
                Sessions,
                Processes,
                Launcher,
                Telemetry,
                Terminator,
                Options,
                timeProvider ?? Time,
                Logger);
    }

    private static readonly DateTimeOffset ProcessStarted = new(2026, 12, 26, 9, 55, 0, TimeSpan.Zero);

    private static RunningProcess AgentProcess(
        int sessionId,
        int processId = 500,
        string? path = AgentPath,
        DateTimeOffset? startTime = null) =>
        new(processId, 1, sessionId, path, startTime ?? ProcessStarted);

    [Fact]
    public void Launches_agent_in_interactive_child_session_and_skips_others()
    {
        var harness = new Harness();
        harness.Sessions.Sessions =
            [ServiceSession, Admin, DisconnectedChild, BlankUser, Child];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();

        Assert.Equal([(Child.SessionId, AgentPath)], harness.Launcher.Requests);
        var monitored = Assert.Single(harness.Processes.Requests);
        Assert.Equal([Child.SessionId], monitored.ToArray());
        var log = Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Information);
        Assert.Contains("Агент запущен", log.Message);
        Assert.Contains("сессии 1", log.Message);
        Assert.Contains(@"TESTPC\Child", log.Message);
        Assert.Contains(AgentPath, log.Message);
        Assert.DoesNotContain(harness.Logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public void CheckOnce_uses_lightweight_process_path_lookup()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Processes.Processes = [AgentProcess(Child.SessionId)];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();

        Assert.Equal(1, harness.Processes.PathCalls);
        var request = Assert.Single(harness.Processes.Requests);
        Assert.Equal([Child.SessionId], request.ToArray());
    }

    [Fact]
    public void Does_nothing_when_only_admin_service_and_non_interactive_sessions_exist()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [ServiceSession, Admin, DisconnectedChild, BlankUser];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();

        Assert.Empty(harness.Launcher.Requests);
        Assert.Empty(harness.Processes.Requests);
        Assert.DoesNotContain(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент запущен"));
        Assert.DoesNotContain(harness.Logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public void Does_not_launch_when_agent_already_running_in_child_session()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Processes.Processes =
        [
            AgentProcess(Child.SessionId, path: @"c:/program files/timeguard/./TimeGuard.App.exe"),
        ];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        supervisor.CheckOnce();

        Assert.Empty(harness.Launcher.Requests);
        var log = Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Information);
        Assert.Contains("Агент уже работает", log.Message);
        Assert.Contains("сессии 1", log.Message);
        Assert.DoesNotContain(harness.Logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public void Terminates_foreign_agent_and_ignores_agent_like_processes_in_other_sessions()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child, SecondChild];
        var foreign = AgentProcess(Child.SessionId, 501, @"C:\Other\TimeGuard.App.exe");
        harness.Processes.Processes =
        [
            AgentProcess(SecondChild.SessionId, 600),
            foreign,
        ];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();

        Assert.Empty(harness.Launcher.Requests);
        Assert.Equal([foreign], harness.Terminator.Requests);
        Assert.Contains(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("другого пути")
            && entry.Message.Contains("PID 501"));
        Assert.Contains(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("Агент уже работает")
            && entry.Message.Contains("сессии 4"));
        Assert.DoesNotContain(harness.Logger.Entries, entry =>
            entry.Message.Contains("Агент запущен в сессии 4"));
        Assert.DoesNotContain(harness.Terminator.Requests, process =>
            process.SessionId != Child.SessionId);
    }

    [Fact]
    public void Does_not_launch_again_before_restart_delay_and_logs_restart()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(1);
        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(5);
        supervisor.CheckOnce();

        Assert.Equal(2, harness.Launcher.Requests.Count);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент запущен"));
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент перезапущен"));
        Assert.DoesNotContain(harness.Logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public void Restarts_after_observed_process_disappears_only_after_delay()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Processes.Processes = [AgentProcess(Child.SessionId)];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Empty(harness.Launcher.Requests);

        harness.Processes.Processes = [];
        var disappearedAt = harness.Time.UtcNow.AddSeconds(10);
        harness.Time.UtcNow = disappearedAt;
        supervisor.CheckOnce();
        Assert.Empty(harness.Launcher.Requests);

        harness.Time.UtcNow = disappearedAt.AddSeconds(4);
        supervisor.CheckOnce();
        Assert.Empty(harness.Launcher.Requests);

        harness.Time.UtcNow = disappearedAt.AddSeconds(5);
        supervisor.CheckOnce();
        var launch = Assert.Single(harness.Launcher.Requests);
        Assert.Equal((Child.SessionId, AgentPath), launch);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент перезапущен"));
        Assert.DoesNotContain(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент запущен"));

        harness.Processes.Processes = [AgentProcess(Child.SessionId, 600)];
        harness.Time.UtcNow = disappearedAt.AddSeconds(6);
        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);
        Assert.Single(harness.Logger.Entries, entry => entry.Message.Contains("Агент уже работает"));
    }

    [Fact]
    public void Launch_failure_logs_warning_once_and_retries_after_delay()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Launcher.Handler = (_, _) => (false, 5);
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);
        var warning = Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("ошибка Win32 5", warning.Message);
        Assert.Contains(AgentPath, warning.Message);
        Assert.Contains("сессии 1", warning.Message);

        harness.Time.UtcNow = start.AddSeconds(1);
        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(5);
        supervisor.CheckOnce();
        Assert.Equal(2, harness.Launcher.Requests.Count);
        Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Warning);

        harness.Launcher.Handler = (_, _) => (true, 0);
        harness.Time.UtcNow = start.AddSeconds(10);
        supervisor.CheckOnce();
        Assert.Equal(3, harness.Launcher.Requests.Count);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент запущен"));
        Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Warning);

        harness.Processes.Processes = [AgentProcess(Child.SessionId)];
        harness.Time.UtcNow = start.AddSeconds(11);
        supervisor.CheckOnce();

        harness.Processes.Processes = [];
        harness.Launcher.Handler = (_, _) => (false, 2);
        harness.Time.UtcNow = start.AddSeconds(20);
        supervisor.CheckOnce();
        harness.Time.UtcNow = start.AddSeconds(25);
        supervisor.CheckOnce();

        Assert.Equal(4, harness.Launcher.Requests.Count);
        var warnings = harness.Logger.Entries
            .Where(entry => entry.Level == LogLevel.Warning)
            .ToArray();
        Assert.Equal(2, warnings.Length);
        Assert.Contains("ошибка Win32 5", warnings[0].Message);
        Assert.Contains("ошибка Win32 2", warnings[1].Message);
    }

    [Fact]
    public void Different_launch_error_code_is_logged_but_repeated_same_code_is_not_spammed()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Launcher.Handler = (_, _) => (false, 5);
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();

        harness.Time.UtcNow = start.AddSeconds(5);
        harness.Launcher.Handler = (_, _) => (false, 2);
        supervisor.CheckOnce();

        harness.Time.UtcNow = start.AddSeconds(10);
        supervisor.CheckOnce();

        Assert.Equal(3, harness.Launcher.Requests.Count);
        var warnings = harness.Logger.Entries
            .Where(entry => entry.Level == LogLevel.Warning)
            .ToArray();
        Assert.Equal(2, warnings.Length);
        Assert.Contains("ошибка Win32 5", warnings[0].Message);
        Assert.Contains("ошибка Win32 2", warnings[1].Message);
    }

    [Fact]
    public void Launcher_exception_is_logged_once_and_retried_after_delay()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        var attempts = 0;
        harness.Launcher.Handler = (_, _) =>
        {
            if (Interlocked.Increment(ref attempts) <= 2)
            {
                throw new InvalidOperationException("launch failed");
            }

            return (true, 0);
        };
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        harness.Time.UtcNow = start.AddSeconds(1);
        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(5);
        supervisor.CheckOnce();
        Assert.Equal(2, harness.Launcher.Requests.Count);

        harness.Time.UtcNow = start.AddSeconds(10);
        supervisor.CheckOnce();

        Assert.Equal(3, harness.Launcher.Requests.Count);
        var warning = Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.IsType<InvalidOperationException>(warning.Exception);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент запущен"));
    }

    [Fact]
    public void Session_provider_failure_blocks_launch_and_logs_once_until_recovery()
    {
        var harness = new Harness();
        harness.Sessions.Handler = () => throw new InvalidOperationException("sessions failed");
        harness.Sessions.Sessions = [Child];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        harness.Time.UtcNow = harness.Time.UtcNow.AddSeconds(1);
        supervisor.CheckOnce();

        Assert.Empty(harness.Launcher.Requests);
        var error = Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.IsType<InvalidOperationException>(error.Exception);

        harness.Sessions.Handler = null;
        harness.Time.UtcNow = harness.Time.UtcNow.AddSeconds(10);
        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);
        Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Error);

        harness.Sessions.Handler = () => throw new InvalidOperationException("sessions failed again");
        supervisor.CheckOnce();
        Assert.Equal(2, harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Error));
    }

    [Fact]
    public void Process_provider_failure_blocks_launch_and_logs_once_until_recovery()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Processes.Handler = _ => throw new InvalidOperationException("processes failed");
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        harness.Time.UtcNow = harness.Time.UtcNow.AddSeconds(1);
        supervisor.CheckOnce();

        Assert.Empty(harness.Launcher.Requests);
        var error = Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.IsType<InvalidOperationException>(error.Exception);

        harness.Processes.Handler = _ => [];
        supervisor.CheckOnce();

        Assert.Single(harness.Launcher.Requests);
        Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public void Null_process_snapshot_is_treated_as_failure_and_blocks_launch()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Processes.Handler = _ => null!;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();

        Assert.Empty(harness.Launcher.Requests);
        var error = Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.IsType<InvalidOperationException>(error.Exception);

        harness.Processes.Handler = _ => [];
        supervisor.CheckOnce();

        Assert.Single(harness.Launcher.Requests);
    }

    [Fact]
    public void Multiple_child_sessions_are_processed_independently()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child, SecondChild];
        harness.Processes.Processes = [AgentProcess(SecondChild.SessionId, 700)];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();

        Assert.Equal([(Child.SessionId, AgentPath)], harness.Launcher.Requests);
        Assert.Contains(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("Агент уже работает")
            && entry.Message.Contains("сессии 4"));
        Assert.Contains(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("Агент запущен")
            && entry.Message.Contains("сессии 1"));
    }

    [Fact]
    public void Session_disappearance_resets_state_and_new_launch_is_logged_as_start()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);

        harness.Sessions.Sessions = [];
        supervisor.CheckOnce();
        Assert.Single(harness.Processes.Requests);

        harness.Sessions.Sessions = [Child];
        harness.Time.UtcNow = start.AddSeconds(1);
        supervisor.CheckOnce();

        Assert.Equal(2, harness.Launcher.Requests.Count);
        Assert.Equal(2, harness.Logger.Entries.Count(entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент запущен")));
        Assert.DoesNotContain(harness.Logger.Entries, entry => entry.Message.Contains("Агент перезапущен"));
    }

    [Fact]
    public void Same_session_id_with_different_user_resets_state()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);

        harness.Sessions.Sessions =
        [
            Child with { UserName = @"TESTPC\OtherChild", Sid = "S-1-5-21-9999" },
        ];
        supervisor.CheckOnce();

        Assert.Equal(2, harness.Launcher.Requests.Count);
        Assert.Equal(2, harness.Logger.Entries.Count(entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент запущен")));
    }

    [Fact]
    public void Unchanged_running_agent_does_not_repeat_logs()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Processes.Processes = [AgentProcess(Child.SessionId)];
        var supervisor = harness.CreateSupervisor();

        for (var index = 0; index < 5; index++)
        {
            supervisor.CheckOnce();
        }

        Assert.Empty(harness.Launcher.Requests);
        Assert.Single(harness.Logger.Entries, entry => entry.Message.Contains("Агент уже работает"));
        Assert.DoesNotContain(harness.Logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public void Healthy_agent_is_not_terminated_until_telemetry_stays_stale_for_health_timeout()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        var process = AgentProcess(Child.SessionId);
        harness.Processes.Processes = [process];
        harness.Telemetry.FreshSessions.Add(Child.SessionId);
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        harness.Time.UtcNow = start.AddSeconds(100);
        supervisor.CheckOnce();
        Assert.Empty(harness.Terminator.Requests);

        harness.Telemetry.FreshSessions.Clear();
        supervisor.CheckOnce();
        harness.Time.UtcNow = start.AddSeconds(129);
        supervisor.CheckOnce();
        Assert.Empty(harness.Terminator.Requests);

        harness.Time.UtcNow = start.AddSeconds(130);
        supervisor.CheckOnce();

        var terminated = Assert.Single(harness.Terminator.Requests);
        Assert.Same(process, terminated);
        Assert.Equal(ProcessStarted, terminated.StartTime);
        Assert.Empty(harness.Launcher.Requests);
    }

    [Fact]
    public void Stale_agent_is_terminated_after_grace_and_restarted_after_disappearance_delay()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        var process = AgentProcess(Child.SessionId);
        harness.Processes.Processes = [process];
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Empty(harness.Terminator.Requests);

        harness.Time.UtcNow = start.AddSeconds(29);
        supervisor.CheckOnce();
        Assert.Empty(harness.Terminator.Requests);

        harness.Time.UtcNow = start.AddSeconds(30);
        supervisor.CheckOnce();
        Assert.Same(process, Assert.Single(harness.Terminator.Requests));
        Assert.Empty(harness.Launcher.Requests);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("не присылает свежих")
            && entry.Message.Contains("PID 500"));

        harness.Processes.Processes = [];
        harness.Time.UtcNow = start.AddSeconds(35);
        supervisor.CheckOnce();
        Assert.Empty(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(39);
        supervisor.CheckOnce();
        Assert.Empty(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(40);
        supervisor.CheckOnce();
        Assert.Equal([(Child.SessionId, AgentPath)], harness.Launcher.Requests);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент перезапущен"));
    }

    [Fact]
    public void Failed_termination_is_throttled_and_warned_once_per_process()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        var process = AgentProcess(Child.SessionId);
        harness.Processes.Processes = [process];
        harness.Terminator.Handler = _ =>
            new ProcessTerminationResult(ProcessTerminationOutcome.AccessDenied, 5);
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        harness.Time.UtcNow = start.AddSeconds(30);
        supervisor.CheckOnce();
        Assert.Single(harness.Terminator.Requests);
        Assert.Equal(2, harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Warning));

        for (var seconds = 35; seconds < 60; seconds += 5)
        {
            harness.Time.UtcNow = start.AddSeconds(seconds);
            supervisor.CheckOnce();
        }

        Assert.Single(harness.Terminator.Requests);
        Assert.Equal(2, harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
        Assert.Empty(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(60);
        supervisor.CheckOnce();
        Assert.Equal(2, harness.Terminator.Requests.Count);
        Assert.Equal(2, harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
        Assert.Empty(harness.Launcher.Requests);
    }

    [Fact]
    public void Terminator_exception_is_throttled_and_warned_once()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Processes.Processes = [AgentProcess(Child.SessionId)];
        harness.Terminator.Handler = _ => throw new InvalidOperationException("terminate failed");
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        harness.Time.UtcNow = start.AddSeconds(30);
        supervisor.CheckOnce();
        Assert.Single(harness.Terminator.Requests);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning
            && entry.Exception is InvalidOperationException);

        harness.Time.UtcNow = start.AddSeconds(35);
        supervisor.CheckOnce();
        Assert.Single(harness.Terminator.Requests);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning
            && entry.Exception is InvalidOperationException);

        harness.Time.UtcNow = start.AddSeconds(60);
        supervisor.CheckOnce();
        Assert.Equal(2, harness.Terminator.Requests.Count);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning
            && entry.Exception is InvalidOperationException);
    }

    [Fact]
    public void Foreign_agent_is_terminated_once_and_installed_agent_waits_for_removal_and_delay()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        var foreign = AgentProcess(Child.SessionId, 501, @"C:\Other\TimeGuard.App.exe");
        harness.Processes.Processes = [foreign];
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Same(foreign, Assert.Single(harness.Terminator.Requests));
        Assert.Empty(harness.Launcher.Requests);
        var warning = Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("другого пути", warning.Message);
        Assert.Contains("PID 501", warning.Message);

        harness.Time.UtcNow = start.AddSeconds(5);
        supervisor.CheckOnce();
        Assert.Single(harness.Terminator.Requests);
        Assert.Empty(harness.Launcher.Requests);
        Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Warning);

        harness.Time.UtcNow = start.AddSeconds(10);
        harness.Processes.Processes = [];
        supervisor.CheckOnce();
        Assert.Empty(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(14);
        supervisor.CheckOnce();
        Assert.Empty(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(15);
        supervisor.CheckOnce();
        Assert.Equal([(Child.SessionId, AgentPath)], harness.Launcher.Requests);
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент запущен"));
        Assert.DoesNotContain(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент перезапущен"));
    }

    [Fact]
    public void Foreign_termination_failure_is_throttled_and_warned_once()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Processes.Processes =
        [
            AgentProcess(Child.SessionId, 501, @"C:\Other\TimeGuard.App.exe"),
        ];
        harness.Terminator.Handler = _ =>
            new ProcessTerminationResult(ProcessTerminationOutcome.Failed, 5);
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Single(harness.Terminator.Requests);
        Assert.Equal(2, harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Warning));

        harness.Time.UtcNow = start.AddSeconds(5);
        supervisor.CheckOnce();
        Assert.Single(harness.Terminator.Requests);
        Assert.Equal(2, harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
        Assert.Empty(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(30);
        supervisor.CheckOnce();
        Assert.Equal(2, harness.Terminator.Requests.Count);
        Assert.Equal(2, harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
        Assert.Empty(harness.Launcher.Requests);
    }

    [Fact]
    public void Foreign_agents_in_unmonitored_sessions_are_not_touched()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [ServiceSession, Admin, DisconnectedChild, Child];
        harness.Processes.Processes =
        [
            AgentProcess(ServiceSession.SessionId, 601, @"C:\Other\TimeGuard.App.exe"),
            AgentProcess(Admin.SessionId, 602, @"C:\Other\TimeGuard.App.exe"),
            AgentProcess(DisconnectedChild.SessionId, 603, @"C:\Other\TimeGuard.App.exe"),
        ];
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();

        Assert.Empty(harness.Terminator.Requests);
        Assert.Equal([(Child.SessionId, AgentPath)], harness.Launcher.Requests);
        Assert.DoesNotContain(harness.Logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public void Repeated_unconfirmed_launches_use_exponential_backoff()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        var start = harness.Time.UtcNow;
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Single(harness.Launcher.Requests);

        harness.Time.UtcNow = start.AddSeconds(5);
        supervisor.CheckOnce();
        Assert.Equal(2, harness.Launcher.Requests.Count);

        harness.Time.UtcNow = start.AddSeconds(10);
        supervisor.CheckOnce();
        Assert.Equal(2, harness.Launcher.Requests.Count);

        harness.Time.UtcNow = start.AddSeconds(15);
        supervisor.CheckOnce();
        Assert.Equal(3, harness.Launcher.Requests.Count);

        harness.Time.UtcNow = start.AddSeconds(34);
        supervisor.CheckOnce();
        Assert.Equal(3, harness.Launcher.Requests.Count);

        harness.Time.UtcNow = start.AddSeconds(35);
        supervisor.CheckOnce();
        Assert.Equal(4, harness.Launcher.Requests.Count);
    }

    [Fact]
    public async Task Worker_starts_immediately_and_logs_start_and_stop()
    {
        var harness = new Harness();
        harness.Sessions.Sessions = [Child];
        harness.Options = new AgentOptions
        {
            ExecutablePath = AgentPath,
            CheckInterval = TimeSpan.FromMilliseconds(10),
            RestartDelay = TimeSpan.FromHours(1),
        };
        var launchSignal = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Launcher.Handler = (sessionId, _) =>
        {
            launchSignal.TrySetResult(sessionId);
            return (true, 0);
        };
        var worker = harness.CreateSupervisor(TimeProvider.System);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            Assert.Equal(Child.SessionId, await launchSignal.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.Single(harness.Launcher.Requests);
        Assert.Contains(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("Супервизор агента запущен")
            && entry.Message.Contains(AgentPath));
        Assert.Contains(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Агент запущен"));
        Assert.Single(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("Супервизор агента остановлен"));
    }

    [Fact]
    public void Constructor_validates_arguments_and_options()
    {
        var sessions = new FakeUserSessionProvider();
        var processes = new FakeProcessSnapshotProvider();
        var launcher = new FakeAgentProcessLauncher();
        var telemetry = new FakeAgentTelemetryStore();
        var terminator = new FakeProcessTerminator();
        var options = new AgentOptions { ExecutablePath = AgentPath };
        var time = TimeProvider.System;
        var logger = new RecordingLogger<AgentSupervisor>();

        Assert.Throws<ArgumentNullException>(() =>
            new AgentSupervisor(null!, processes, launcher, telemetry, terminator, options, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new AgentSupervisor(sessions, null!, launcher, telemetry, terminator, options, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new AgentSupervisor(sessions, processes, null!, telemetry, terminator, options, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new AgentSupervisor(sessions, processes, launcher, null!, terminator, options, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new AgentSupervisor(sessions, processes, launcher, telemetry, null!, options, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new AgentSupervisor(sessions, processes, launcher, telemetry, terminator, null!, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new AgentSupervisor(sessions, processes, launcher, telemetry, terminator, options, null!, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new AgentSupervisor(sessions, processes, launcher, telemetry, terminator, options, time, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AgentSupervisor(
                sessions,
                processes,
                launcher,
                telemetry,
                terminator,
                new AgentOptions { ExecutablePath = AgentPath, CheckInterval = TimeSpan.Zero },
                time,
                logger));
        var relative = Assert.Throws<ArgumentException>(() =>
            new AgentSupervisor(
                sessions,
                processes,
                launcher,
                telemetry,
                terminator,
                new AgentOptions { ExecutablePath = "TimeGuard.App.exe" },
                time,
                logger));
        Assert.Equal(nameof(AgentOptions.ExecutablePath), relative.ParamName);
    }

    [Fact]
    public void Session_provider_recovery_followed_by_process_failure_logs_both_errors()
    {
        var harness = new Harness();
        harness.Sessions.Handler = () => throw new InvalidOperationException("sessions failed");
        var supervisor = harness.CreateSupervisor();

        supervisor.CheckOnce();
        Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Error);

        harness.Sessions.Handler = null;
        harness.Sessions.Sessions = [Child];
        harness.Processes.Handler = _ => throw new InvalidOperationException("processes failed");
        supervisor.CheckOnce();

        Assert.Empty(harness.Launcher.Requests);
        Assert.Equal(2, harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Error));

        harness.Processes.Handler = _ => [];
        supervisor.CheckOnce();

        Assert.Single(harness.Launcher.Requests);
        Assert.Equal(2, harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Error));
    }
}
