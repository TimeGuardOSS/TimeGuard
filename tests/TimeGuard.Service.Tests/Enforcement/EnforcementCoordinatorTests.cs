using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Enforcement;

namespace TimeGuard.Service.Tests.Enforcement;

public sealed class EnforcementCoordinatorTests
{
    private const string ForbiddenPath = @"C:\Games\forbidden.exe";
    private const string NormalPath = @"C:\Games\game.exe";
    private const string UnlimitedPath = @"C:\Games\allowed.exe";
    private const string SystemPath = @"C:\Windows\System32\svchost.exe";
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ProcessStart = Start.AddMinutes(-5);
    private static readonly UserSessionInfo Child = new(1, @"TESTPC\Child", false, true, "S-1-5-21-1");
    private static readonly UserSessionInfo Admin = new(2, @"TESTPC\Admin", true, true, "S-1-5-21-2");

    private sealed class MutableTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = Start;

        public override DateTimeOffset GetUtcNow() => UtcNow;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class Fixture
    {
        public Fixture(
            EnforcementOptions? options = null,
            int serviceProcessId = 9999,
            Action<TimeGuardSettings>? configure = null)
        {
            var settings = TimeGuardSettings.CreateDefault();
            settings.AppRules.Add(AppRule.CreatePath(ForbiddenPath, AppStatus.Forbidden));
            settings.AppRules.Add(AppRule.CreatePath(UnlimitedPath, AppStatus.Unlimited));
            configure?.Invoke(settings);

            Matcher = new AppRuleMatcher(settings.AppRules, settings.SystemRoot);
            var policy = new ProtectedProcessPolicy(serviceProcessId);
            Coordinator = new EnforcementCoordinator(
                Closer,
                Terminator,
                policy,
                options ?? new EnforcementOptions(),
                Time,
                Logger);
        }

        public MutableTimeProvider Time { get; } = new();

        public FakeWindowCloser Closer { get; } = new();

        public FakeProcessTerminator Terminator { get; } = new();

        public RecordingLogger<EnforcementCoordinator> Logger { get; } = new();

        public AppRuleMatcher Matcher { get; }

        public EnforcementCoordinator Coordinator { get; }

        public MonitoringSnapshot Snapshot(params RunningProcess[] processes) =>
            new([Child, Admin], processes);
    }

    private static RunningProcess Process(
        int pid = 100,
        string? path = ForbiddenPath,
        int sessionId = 1,
        int parentPid = 1,
        DateTimeOffset? startTime = null,
        string? owner = @"TESTPC\Child",
        string? sha256 = null) =>
        new(pid, parentPid, sessionId, path, startTime ?? ProcessStart, sha256, owner);

    [Fact]
    public void Forbidden_process_gets_soft_close_then_is_terminated_only_after_timeout()
    {
        var fixture = new Fixture();
        var process = Process();

        fixture.Coordinator.Apply(fixture.Snapshot(process), fixture.Matcher, isExhausted: false);

        Assert.Equal([100], fixture.Closer.Requests);
        Assert.Empty(fixture.Terminator.Requests);
        Assert.Equal(1, fixture.Coordinator.PendingCount);

        fixture.Time.UtcNow = Start.AddSeconds(2);
        fixture.Coordinator.Apply(fixture.Snapshot(process), fixture.Matcher, isExhausted: false);
        Assert.Equal([100], fixture.Closer.Requests);
        Assert.Empty(fixture.Terminator.Requests);
        Assert.Equal(1, fixture.Coordinator.PendingCount);

        fixture.Time.UtcNow = Start.AddSeconds(3);
        fixture.Coordinator.Apply(fixture.Snapshot(process), fixture.Matcher, isExhausted: false);

        Assert.Equal([100], fixture.Closer.Requests);
        Assert.Equal([process], fixture.Terminator.Requests);
        Assert.Equal(0, fixture.Coordinator.PendingCount);
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("Мягкое закрытие приложения")
            && entry.Message.Contains("WM_CLOSE")
            && entry.Message.Contains("100"));
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("Принудительное завершение после таймаута")
            && entry.Message.Contains("процессов в дереве 1")
            && entry.Message.Contains("завершено 1"));
    }

    [Fact]
    public void Forbidden_launch_is_logged_once_per_process_identity()
    {
        var fixture = new Fixture();
        var original = Process(100);
        fixture.Coordinator.Apply(fixture.Snapshot(original), fixture.Matcher, isExhausted: false);

        fixture.Time.UtcNow = Start.AddSeconds(1);
        fixture.Coordinator.Apply(fixture.Snapshot(original), fixture.Matcher, isExhausted: false);

        var launch = Assert.Single(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("запуск запрещённого приложения"));
        Assert.Contains(ForbiddenPath, launch.Message);
        Assert.Contains("100", launch.Message);

        fixture.Time.UtcNow = Start.AddSeconds(3);
        fixture.Coordinator.Apply(fixture.Snapshot(original), fixture.Matcher, isExhausted: false);
        Assert.Single(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("запуск запрещённого приложения"));

        var replacement = Process(100, startTime: ProcessStart.AddSeconds(30));
        fixture.Time.UtcNow = Start.AddSeconds(4);
        fixture.Coordinator.Apply(fixture.Snapshot(replacement), fixture.Matcher, isExhausted: false);
        Assert.Equal(2, fixture.Logger.Entries.Count(entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("запуск запрещённого приложения")));
    }

    [Fact]
    public void New_forbidden_launch_attempts_are_available_for_notifications_once()
    {
        var fixture = new Fixture();
        var original = Process(100);
        fixture.Coordinator.Apply(fixture.Snapshot(original), fixture.Matcher, isExhausted: false);
        fixture.Coordinator.Apply(fixture.Snapshot(original), fixture.Matcher, isExhausted: false);

        var attempts = fixture.Coordinator.DrainForbiddenLaunchAttempts();
        var attempt = Assert.Single(attempts);
        Assert.Equal(ForbiddenPath, attempt.ExecutablePath);
        Assert.Equal(original.SessionId, attempt.SessionId);
        Assert.Equal(original.ProcessId, attempt.ProcessId);
        Assert.Empty(fixture.Coordinator.DrainForbiddenLaunchAttempts());

        var replacement = Process(101, startTime: ProcessStart.AddSeconds(30));
        fixture.Coordinator.Apply(fixture.Snapshot(replacement), fixture.Matcher, isExhausted: false);
        var next = Assert.Single(fixture.Coordinator.DrainForbiddenLaunchAttempts());
        Assert.Equal(101, next.ProcessId);
    }

    [Fact]
    public void Process_that_exits_before_deadline_is_not_terminated()
    {
        var fixture = new Fixture();
        var process = Process();

        fixture.Coordinator.Apply(fixture.Snapshot(process), fixture.Matcher, isExhausted: false);
        fixture.Time.UtcNow = Start.AddSeconds(1);
        fixture.Coordinator.Apply(fixture.Snapshot(), fixture.Matcher, isExhausted: false);

        Assert.Equal(0, fixture.Coordinator.PendingCount);
        Assert.Equal([100], fixture.Closer.Requests);
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Debug && entry.Message.Contains("снято"));

        fixture.Time.UtcNow = Start.AddSeconds(4);
        fixture.Coordinator.Apply(fixture.Snapshot(), fixture.Matcher, isExhausted: false);

        Assert.Empty(fixture.Terminator.Requests);
        Assert.Equal(0, fixture.Coordinator.PendingCount);
    }

    [Fact]
    public void Normal_process_is_closed_only_after_limit_is_exhausted()
    {
        var fixture = new Fixture();
        var process = Process(path: NormalPath);

        fixture.Coordinator.Apply(fixture.Snapshot(process), fixture.Matcher, isExhausted: false);
        fixture.Time.UtcNow = Start.AddSeconds(3);
        fixture.Coordinator.Apply(fixture.Snapshot(process), fixture.Matcher, isExhausted: false);

        Assert.Empty(fixture.Closer.Requests);
        Assert.Empty(fixture.Terminator.Requests);

        fixture.Coordinator.Apply(fixture.Snapshot(process), fixture.Matcher, isExhausted: true);

        Assert.Equal([100], fixture.Closer.Requests);
        Assert.Empty(fixture.Terminator.Requests);

        fixture.Time.UtcNow = Start.AddSeconds(6);
        fixture.Coordinator.Apply(fixture.Snapshot(process), fixture.Matcher, isExhausted: true);

        Assert.Equal([process], fixture.Terminator.Requests);
    }

    [Fact]
    public void Unlimited_system_and_service_processes_are_never_touched()
    {
        var fixture = new Fixture(serviceProcessId: 103);
        var processes = new[]
        {
            Process(100, UnlimitedPath),
            Process(101, SystemPath),
            Process(102, NormalPath, owner: @"NT AUTHORITY\SYSTEM"),
            Process(103, NormalPath),
            Process(104, NormalPath, sessionId: Admin.SessionId),
            Process(105, null),
        };

        fixture.Coordinator.Apply(fixture.Snapshot(processes), fixture.Matcher, isExhausted: true);
        fixture.Time.UtcNow = Start.AddSeconds(3);
        fixture.Coordinator.Apply(fixture.Snapshot(processes), fixture.Matcher, isExhausted: true);

        Assert.Empty(fixture.Closer.Requests);
        Assert.Empty(fixture.Terminator.Requests);
        Assert.Equal(0, fixture.Coordinator.PendingCount);
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Debug && entry.Message.Contains("защищён"));
    }

    [Fact]
    public void Process_tree_uses_current_snapshot_and_skips_protected_children()
    {
        var fixture = new Fixture();
        var root = Process(100, parentPid: 1);
        var childNormal = Process(102, NormalPath, parentPid: 100);
        var childUnlimited = Process(101, UnlimitedPath, parentPid: 100);
        var grandchild = Process(104, NormalPath, parentPid: 101);
        var childSystem = Process(105, SystemPath, parentPid: 100);
        var childForeignSession = Process(106, NormalPath, sessionId: Admin.SessionId, parentPid: 100);

        // В момент мягкого закрытия дочерних процессов ещё нет.
        fixture.Coordinator.Apply(fixture.Snapshot(root), fixture.Matcher, isExhausted: false);
        Assert.Equal([100], fixture.Closer.Requests);

        fixture.Time.UtcNow = Start.AddSeconds(3);
        var all = new[] { root, childNormal, childUnlimited, grandchild, childSystem, childForeignSession };
        fixture.Coordinator.Apply(fixture.Snapshot(all), fixture.Matcher, isExhausted: false);

        Assert.Equal([100], fixture.Closer.Requests);
        Assert.Equal([root, childNormal], fixture.Terminator.Requests);
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("процессов в дереве 3")
            && entry.Message.Contains("завершено 2")
            && entry.Message.Contains("пропущено 1"));
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Debug && entry.Message.Contains("105"));
    }

    [Fact]
    public void Access_denied_and_exceptions_are_logged_without_breaking_tick()
    {
        var fixture = new Fixture();
        var first = Process(100);
        var second = Process(101);
        fixture.Closer.Handler = pid =>
            pid == 100 ? throw new IOException("closer failed") : new WindowCloseResult(1, 1, 0);
        fixture.Terminator.Handler = process => process.ProcessId switch
        {
            100 => new ProcessTerminationResult(ProcessTerminationOutcome.AccessDenied, 5),
            _ => throw new InvalidOperationException("terminator failed"),
        };

        fixture.Coordinator.Apply(fixture.Snapshot(first, second), fixture.Matcher, isExhausted: true);

        Assert.Equal([100, 101], fixture.Closer.Requests);
        Assert.Equal(2, fixture.Coordinator.PendingCount);
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("Не удалось отправить WM_CLOSE"));

        fixture.Time.UtcNow = Start.AddSeconds(3);
        fixture.Coordinator.Apply(fixture.Snapshot(first, second), fixture.Matcher, isExhausted: true);

        Assert.Equal([first, second], fixture.Terminator.Requests);
        Assert.Equal(0, fixture.Coordinator.PendingCount);
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("Ошибка принудительного завершения"));
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("отказов в доступе 1"));
        Assert.Contains(fixture.Logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("прочих ошибок 1"));
        Assert.Equal(2, fixture.Logger.Entries.Count(entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("Не все процессы дерева")));
        var treeWarnings = fixture.Logger.Entries.Where(entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("Не все процессы дерева")).ToArray();
        Assert.Contains(treeWarnings, entry => entry.Message.Contains("отказов в доступе 1"));
        Assert.Contains(treeWarnings, entry => entry.Message.Contains("прочих ошибок 1"));
    }

    [Fact]
    public void Reused_pid_gets_new_soft_close_and_deadline_instead_of_old_kill()
    {
        var fixture = new Fixture();
        var original = Process(100, startTime: ProcessStart);
        var replacement = Process(100, startTime: ProcessStart.AddSeconds(30));

        fixture.Coordinator.Apply(fixture.Snapshot(original), fixture.Matcher, isExhausted: false);
        fixture.Time.UtcNow = Start.AddSeconds(1);
        fixture.Coordinator.Apply(fixture.Snapshot(replacement), fixture.Matcher, isExhausted: false);

        Assert.Equal([100, 100], fixture.Closer.Requests);
        Assert.Equal(1, fixture.Coordinator.PendingCount);

        fixture.Time.UtcNow = Start.AddSeconds(3);
        fixture.Coordinator.Apply(fixture.Snapshot(replacement), fixture.Matcher, isExhausted: false);
        Assert.Empty(fixture.Terminator.Requests);
        Assert.Equal(1, fixture.Coordinator.PendingCount);

        fixture.Time.UtcNow = Start.AddSeconds(4);
        fixture.Coordinator.Apply(fixture.Snapshot(replacement), fixture.Matcher, isExhausted: false);
        Assert.Equal([replacement], fixture.Terminator.Requests);
        Assert.Equal(0, fixture.Coordinator.PendingCount);
    }

    [Fact]
    public void Process_that_becomes_protected_before_deadline_is_not_terminated()
    {
        var fixture = new Fixture();
        var process = Process(100);
        var protectedProcess = Process(100, owner: @"NT AUTHORITY\SYSTEM");

        fixture.Coordinator.Apply(fixture.Snapshot(process), fixture.Matcher, isExhausted: false);
        fixture.Time.UtcNow = Start.AddSeconds(1);
        fixture.Coordinator.Apply(fixture.Snapshot(protectedProcess), fixture.Matcher, isExhausted: false);

        Assert.Equal(0, fixture.Coordinator.PendingCount);
        Assert.Equal([100], fixture.Closer.Requests);
        Assert.Empty(fixture.Terminator.Requests);

        fixture.Time.UtcNow = Start.AddSeconds(4);
        fixture.Coordinator.Apply(fixture.Snapshot(protectedProcess), fixture.Matcher, isExhausted: false);
        Assert.Empty(fixture.Terminator.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_rejects_invalid_options(int timeoutSeconds)
    {
        var options = new EnforcementOptions { CloseTimeout = TimeSpan.FromSeconds(timeoutSeconds) };

        Assert.Throws<ArgumentOutOfRangeException>(() => new Fixture(options));
    }

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        var options = new EnforcementOptions();
        var time = new MutableTimeProvider();
        var logger = new RecordingLogger<EnforcementCoordinator>();
        var policy = new ProtectedProcessPolicy(9999);
        var closer = new FakeWindowCloser();
        var terminator = new FakeProcessTerminator();

        Assert.Throws<ArgumentNullException>(() =>
            new EnforcementCoordinator(null!, terminator, policy, options, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new EnforcementCoordinator(closer, null!, policy, options, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new EnforcementCoordinator(closer, terminator, null!, options, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new EnforcementCoordinator(closer, terminator, policy, null!, time, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new EnforcementCoordinator(closer, terminator, policy, options, null!, logger));
        Assert.Throws<ArgumentNullException>(() =>
            new EnforcementCoordinator(closer, terminator, policy, options, time, null!));
    }
}
