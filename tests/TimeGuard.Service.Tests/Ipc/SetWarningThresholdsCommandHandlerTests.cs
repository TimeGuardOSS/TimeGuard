using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Ipc.Commands;
using TimeGuard.Service.Tests.Monitoring;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class SetWarningThresholdsCommandHandlerTests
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
            new()
            {
                Accounting = new IpcAccountingSummarySnapshot(),
            };
    }

    private static (SetWarningThresholdsCommandHandler Handler, FakeSettingsService Settings, StubStatusProvider Status)
        Create()
    {
        var settings = new FakeSettingsService();
        settings.Initialize(TimeGuard.Core.TimeGuardSettings.CreateDefault());
        var status = new StubStatusProvider();
        return (new SetWarningThresholdsCommandHandler(settings, status), settings, status);
    }

    [Fact]
    public void Handler_replaces_thresholds_and_returns_status_snapshot()
    {
        var (handler, settings, status) = Create();

        var response = handler.Handle(
            new SetWarningThresholdsRequest { Minutes = [15, 5, 1] },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.NotNull(response.Status);
        Assert.Equal(1, status.Calls);
        Assert.Equal([15, 5, 1], settings.Settings.WarningThresholdMinutes);
    }

    [Fact]
    public void Handler_allows_disabling_warnings_with_empty_list()
    {
        var (handler, settings, _) = Create();

        var response = handler.Handle(
            new SetWarningThresholdsRequest { Minutes = [] },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Empty(settings.Settings.WarningThresholdMinutes);
    }

    [Fact]
    public void Handler_requires_minutes_list()
    {
        var (handler, settings, _) = Create();

        Assert.Throws<ArgumentException>(() =>
            handler.Handle(
                new SetWarningThresholdsRequest { Minutes = null },
                FakeClientIdentityProvider.Admin));
        Assert.Equal([10, 5, 1], settings.Settings.WarningThresholdMinutes);
    }

    [Theory]
    [InlineData(new[] { 5, 10, 1 })]
    [InlineData(new[] { 10, 10, 1 })]
    [InlineData(new[] { 0, 5, 1 })]
    [InlineData(new[] { 1441, 5, 1 })]
    public void Handler_rejects_invalid_thresholds_without_changing_settings(int[] minutes)
    {
        var (handler, settings, _) = Create();

        Assert.ThrowsAny<ArgumentException>(() =>
            handler.Handle(
                new SetWarningThresholdsRequest { Minutes = [.. minutes] },
                FakeClientIdentityProvider.Admin));
        Assert.Equal([10, 5, 1], settings.Settings.WarningThresholdMinutes);
    }
}
