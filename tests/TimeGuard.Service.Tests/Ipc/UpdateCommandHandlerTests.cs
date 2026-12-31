using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc.Commands;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class UpdateCommandHandlerTests
{
    private sealed class FakeUpdateCheckService : IUpdateCheckService
    {
        public IpcUpdateStatusSnapshot Snapshot { get; set; } = new()
        {
            CurrentVersion = "3.0.0",
            Status = UpdateCheckStatus.Idle,
            AutoCheckEnabled = true,
        };

        public int GetSnapshotCalls { get; private set; }

        public int RequestManualCheckCalls { get; private set; }

        public List<bool> SetAutoCheckCalls { get; } = [];

        public IpcUpdateStatusSnapshot GetSnapshot()
        {
            GetSnapshotCalls++;
            return Snapshot;
        }

        public void RequestManualCheck()
        {
            RequestManualCheckCalls++;
            Snapshot = Snapshot with { Status = UpdateCheckStatus.Checking };
        }

        public IpcUpdateStatusSnapshot SetAutoCheckEnabled(bool enabled)
        {
            SetAutoCheckCalls.Add(enabled);
            Snapshot = Snapshot with { AutoCheckEnabled = enabled };
            return Snapshot;
        }
    }

    [Fact]
    public void Update_status_handler_returns_service_snapshot()
    {
        var service = new FakeUpdateCheckService
        {
            Snapshot = new IpcUpdateStatusSnapshot
            {
                CurrentVersion = "3.0.0",
                LatestVersion = "3.1.0",
                Status = UpdateCheckStatus.Available,
                AutoCheckEnabled = true,
            },
        };
        var handler = new UpdateStatusCommandHandler(service);

        var response = handler.Handle(
            new UpdateStatusRequest(),
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Equal(typeof(UpdateStatusRequest), handler.RequestType);
        Assert.Equal(1, service.GetSnapshotCalls);
        Assert.Same(service.Snapshot, response.UpdateStatus);
    }

    [Fact]
    public void Check_for_updates_handler_requests_manual_check_and_returns_checking_snapshot()
    {
        var service = new FakeUpdateCheckService();
        var handler = new CheckForUpdatesCommandHandler(service);

        var response = handler.Handle(
            new CheckForUpdatesRequest(),
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Equal(typeof(CheckForUpdatesRequest), handler.RequestType);
        Assert.Equal(1, service.RequestManualCheckCalls);
        Assert.Equal(1, service.GetSnapshotCalls);
        Assert.Equal(UpdateCheckStatus.Checking, response.UpdateStatus!.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Set_update_auto_check_handler_passes_value_and_returns_snapshot(bool enabled)
    {
        var service = new FakeUpdateCheckService();
        var handler = new SetUpdateAutoCheckCommandHandler(service);

        var response = handler.Handle(
            new SetUpdateAutoCheckRequest { Enabled = enabled },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Equal(typeof(SetUpdateAutoCheckRequest), handler.RequestType);
        Assert.Equal([enabled], service.SetAutoCheckCalls);
        Assert.Equal(enabled, response.UpdateStatus!.AutoCheckEnabled);
    }
}
