using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Serialization;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Ipc.Commands;
using TimeGuard.Service.Tests.Monitoring;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class ControlOverrideCommandHandlerTests
{
    private sealed class StubStatusProvider : IIpcStatusProvider
    {
        public int Calls { get; private set; }

        public IpcStatusSnapshot Build()
        {
            Calls++;
            return new IpcStatusSnapshot
            {
                Settings = new IpcSettingsSnapshot(),
                Accounting = new IpcAccountingSnapshot(),
            };
        }

        public IpcStatusSummarySnapshot BuildSummary() =>
            new() { Accounting = new IpcAccountingSummarySnapshot() };
    }

    private static (FakeRuntimeState Runtime, StubStatusProvider Status) Create()
    {
        var runtime = new FakeRuntimeState();
        return (runtime, new StubStatusProvider());
    }

    [Fact]
    public void Grant_bonus_day_calls_runtime_and_returns_status()
    {
        var (runtime, status) = Create();
        var handler = new GrantBonusDayCommandHandler(runtime, status);

        var response = handler.Handle(new GrantBonusDayRequest(), FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Equal(1, runtime.GrantBonusDayCalls);
        Assert.Equal(1, status.Calls);
        Assert.NotNull(response.Status);
    }

    [Fact]
    public void Grant_pause_passes_minutes_and_rejects_invalid_values()
    {
        var (runtime, status) = Create();
        var handler = new GrantControlPauseCommandHandler(runtime, status);

        var response = handler.Handle(
            new GrantControlPauseRequest { Minutes = 180 },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Equal([TimeSpan.FromHours(3)], runtime.ControlPauses);
        Assert.Equal(1, status.Calls);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            handler.Handle(new GrantControlPauseRequest { Minutes = 0 }, FakeClientIdentityProvider.Admin));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            handler.Handle(
                new GrantControlPauseRequest { Minutes = ControlOverrideRules.MaxPauseHours * 60 + 1 },
                FakeClientIdentityProvider.Admin));
        Assert.Single(runtime.ControlPauses);
    }

    [Fact]
    public void Cancel_control_override_calls_runtime_and_returns_status()
    {
        var (runtime, status) = Create();
        var handler = new CancelControlOverrideCommandHandler(runtime, status);

        var response = handler.Handle(new CancelControlOverrideRequest(), FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Equal(1, runtime.CancelControlOverrideCalls);
        Assert.Equal(1, status.Calls);
    }

    [Fact]
    public void Status_provider_copies_override_fields_to_full_and_summary_snapshots()
    {
        var settings = new FakeSettingsService();
        settings.Initialize(TimeGuardSettings.CreateDefault());
        var runtime = new FakeRuntimeState
        {
            Status = new TimeGuardStatus(
                new DateOnly(2026, 12, 21),
                TimeSpan.FromHours(24),
                TimeSpan.FromHours(4),
                TimeSpan.FromHours(20),
                IsExhausted: false,
                ClockRollbackDetected: false,
                new Dictionary<string, long>(),
                DayChanged: false,
                ControlOverride: ControlOverrideKind.BonusDay,
                ControlOverrideExpiresLocal: new DateTime(2026, 12, 22, 4, 0, 0),
                Paused: TimeSpan.FromMinutes(15)),
        };
        var provider = new IpcStatusProvider(
            settings,
            runtime,
            new FakePinService(),
            new FakeTelegramBotService());

        var full = provider.Build();
        var summary = provider.BuildSummary();

        Assert.Equal(ControlOverrideKind.BonusDay, full.Accounting!.ControlOverride);
        Assert.Equal(new DateTime(2026, 12, 22, 4, 0, 0), full.Accounting.ControlOverrideExpiresLocal);
        Assert.Equal(15 * 60_000, full.Accounting.PausedMs);
        Assert.Equal(ControlOverrideKind.BonusDay, summary.Accounting!.ControlOverride);
        Assert.Equal(new DateTime(2026, 12, 22, 4, 0, 0), summary.Accounting.ControlOverrideExpiresLocal);
    }

    [Fact]
    public void Override_requests_roundtrip_through_ipc_serializer()
    {
        var requests = new IpcRequest[]
        {
            new GrantBonusDayRequest(),
            new GrantControlPauseRequest { Minutes = 240 },
            new CancelControlOverrideRequest(),
        };

        foreach (var request in requests)
        {
            var bytes = IpcMessageSerializer.SerializeRequest(request);
            var loaded = IpcMessageSerializer.DeserializeRequest(bytes);
            Assert.Equal(request, loaded);
            Assert.Equal(IpcAccessLevel.AdministratorOrPin, request.AccessLevel);
        }
    }
}
