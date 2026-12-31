using TimeGuard.Agent;

namespace TimeGuard.Agent.Tests;

public sealed class AgentOptionsTests
{
    [Fact]
    public void Defaults_are_five_second_telemetry_and_ten_second_status_poll()
    {
        var options = new AgentOptions();

        Assert.Equal(TimeSpan.FromSeconds(5), options.TelemetryInterval);
        Assert.Equal(TimeSpan.FromSeconds(10), options.StatusPollInterval);
        Assert.Equal(AgentOptions.DefaultTelemetryInterval, options.TelemetryInterval);
        Assert.Equal(AgentOptions.DefaultStatusPollInterval, options.StatusPollInterval);
        options.Validate();
    }

    [Fact]
    public void Non_positive_telemetry_interval_is_rejected()
    {
        var options = new AgentOptions { TelemetryInterval = TimeSpan.Zero };

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
        Assert.Equal(nameof(AgentOptions.TelemetryInterval), ex.ParamName);
    }

    [Fact]
    public void Non_positive_status_interval_is_rejected()
    {
        var options = new AgentOptions { StatusPollInterval = TimeSpan.FromMilliseconds(-1) };

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
        Assert.Equal(nameof(AgentOptions.StatusPollInterval), ex.ParamName);
    }

    [Fact]
    public void Components_reject_invalid_options_on_construction()
    {
        var invalid = new AgentOptions { TelemetryInterval = TimeSpan.Zero };
        var service = new FakeAgentServiceClient();
        var foreground = new FakeForegroundApplicationSource();
        var screenLock = new FakeScreenLockSource();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new AgentTelemetryPublisher(service, foreground, screenLock, invalid));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new AgentLoop(service, foreground, screenLock, invalid));
    }

    [Fact]
    public void Components_reject_null_dependencies()
    {
        var service = new FakeAgentServiceClient();
        var foreground = new FakeForegroundApplicationSource();
        var screenLock = new FakeScreenLockSource();

        Assert.Throws<ArgumentNullException>(
            () => new AgentTelemetryCollector(null!, screenLock));
        Assert.Throws<ArgumentNullException>(
            () => new AgentTelemetryCollector(foreground, null!));
        Assert.Throws<ArgumentNullException>(
            () => new AgentTelemetryPublisher(null!, foreground, screenLock));
        Assert.Throws<ArgumentNullException>(
            () => new AgentTelemetryPublisher(service, null!, screenLock));
        Assert.Throws<ArgumentNullException>(
            () => new AgentTelemetryPublisher(service, foreground, null!));
        Assert.Throws<ArgumentNullException>(
            () => new ServiceStatusPoller(null!));
        Assert.Throws<ArgumentNullException>(
            () => new AgentLoop(null!, foreground, screenLock));
        Assert.Throws<ArgumentNullException>(
            () => new AgentLoop(service, null!, screenLock));
        Assert.Throws<ArgumentNullException>(
            () => new AgentLoop(service, foreground, null!));
    }
}
