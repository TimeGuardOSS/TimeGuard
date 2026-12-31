using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Core;
using TimeGuard.Service.Agents;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Runtime;
using TimeGuard.Service.Scheduling;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Service.Tests.Monitoring;

namespace TimeGuard.Service.Tests.Scheduling;

internal sealed class MutableSchedulingTimeProvider : TimeProvider
{
    public static readonly DateTimeOffset Monday10Offset = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
    public static readonly DateTime Monday10 = new(2026, 12, 21, 10, 0, 0);

    private readonly object _sync = new();
    private DateTimeOffset _utcNow = Monday10Offset;

    public DateTimeOffset UtcNow
    {
        get
        {
            lock (_sync)
            {
                return _utcNow;
            }
        }
        set
        {
            lock (_sync)
            {
                _utcNow = value;
            }
        }
    }

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class SchedulingTestHarness : IDisposable
{
    public const int ServiceProcessId = 9999;
    public static readonly UserSessionInfo Child = new(1, @"TESTPC\Child", false, true, "S-1-5-21-1");
    public static readonly UserSessionInfo Admin = new(2, @"TESTPC\Admin", true, true, "S-1-5-21-2");

    private readonly TempDirectory _temp;

    public SchedulingTestHarness(
        Action<TimeGuardSettings>? configure = null,
        TimeGuardState? initialState = null,
        SchedulingOptions? schedulingOptions = null,
        EnforcementOptions? enforcementOptions = null,
        Func<TimeGuardPaths, IStateStore>? stateStoreFactory = null,
        IObservedApplicationStore? observedApplications = null,
        AgentOptions? agentOptions = null)
    {
        _temp = new TempDirectory();
        Paths = new TimeGuardPaths(_temp.GetPath("data"));
        Time = new MutableSchedulingTimeProvider();

        var settings = TimeGuardSettings.CreateDefault();
        configure?.Invoke(settings);

        Settings = new FakeSettingsService();
        Settings.Initialize(settings);

        Sessions = new FakeUserSessionProvider { Sessions = [Child, Admin] };
        Processes = new FakeProcessSnapshotProvider();
        StateStore = stateStoreFactory?.Invoke(Paths) ?? new StateStore(Paths);
        Runtime = new RuntimeState(
            StateStore,
            Time,
            NullLogger<RuntimeState>.Instance);
        Runtime.Initialize(settings, initialState ?? new TimeGuardState());
        AgentStore = new AgentTelemetryStore(new AgentTelemetryOptions(), Time);
        Collector = new MonitoringSnapshotCollector(Sessions, Processes, AgentStore);
        Coordinator = new EnforcementCoordinator(
            Closer,
            Terminator,
            new ProtectedProcessPolicy(
                ServiceProcessId,
                agentOptions is null ? null : [agentOptions.ExecutablePath]),
            enforcementOptions ?? new EnforcementOptions(),
            Time,
            CoordinatorLogger);
        ObservedApplications = observedApplications ?? new ObservedApplicationStore();
        Processor = new UsageTickProcessor(
            Collector,
            Settings,
            Runtime,
            Coordinator,
            new AgentTelemetryOptions(),
            schedulingOptions ?? new SchedulingOptions(),
            Time,
            ProcessorLogger,
            ObservedApplications,
            agentOptions);
    }

    public TimeGuardPaths Paths { get; }

    public MutableSchedulingTimeProvider Time { get; }

    public FakeSettingsService Settings { get; }

    public FakeUserSessionProvider Sessions { get; }

    public FakeProcessSnapshotProvider Processes { get; }

    public IStateStore StateStore { get; }

    public RuntimeState Runtime { get; }

    public AgentTelemetryStore AgentStore { get; }

    public MonitoringSnapshotCollector Collector { get; }

    public FakeWindowCloser Closer { get; } = new();

    public FakeProcessTerminator Terminator { get; } = new();

    public RecordingLogger<EnforcementCoordinator> CoordinatorLogger { get; } = new();

    public EnforcementCoordinator Coordinator { get; }

    public RecordingLogger<UsageTickProcessor> ProcessorLogger { get; } = new();

    public IObservedApplicationStore ObservedApplications { get; }

    public UsageTickProcessor Processor { get; }

    public TimeGuardState ReadState() => new StateStore(Paths).LoadOrCreate().Value;

    public void Dispose() => _temp.Dispose();
}
