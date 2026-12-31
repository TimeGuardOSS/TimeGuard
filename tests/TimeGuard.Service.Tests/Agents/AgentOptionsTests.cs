using TimeGuard.Service.Agents;

namespace TimeGuard.Service.Tests.Agents;

public sealed class AgentOptionsTests
{
    [Fact]
    public void Defaults_are_valid_and_point_to_agent_executable()
    {
        var options = new AgentOptions();

        options.Validate();
        Assert.EndsWith("TimeGuard.App.exe", options.ExecutablePath);
        Assert.Equal(TimeSpan.FromSeconds(5), options.CheckInterval);
        Assert.Equal(TimeSpan.FromSeconds(5), options.RestartDelay);
        Assert.Equal(TimeSpan.FromSeconds(30), options.HealthTimeout);
    }

    [Fact]
    public void Custom_valid_values_are_accepted()
    {
        var options = new AgentOptions
        {
            ExecutablePath = @"D:\Apps\TimeGuard.App.exe",
            CheckInterval = TimeSpan.FromSeconds(2),
            RestartDelay = TimeSpan.FromSeconds(10),
            HealthTimeout = TimeSpan.FromSeconds(45),
        };

        options.Validate();

        Assert.Equal(@"D:\Apps\TimeGuard.App.exe", options.ExecutablePath);
        Assert.Equal(TimeSpan.FromSeconds(2), options.CheckInterval);
        Assert.Equal(TimeSpan.FromSeconds(10), options.RestartDelay);
        Assert.Equal(TimeSpan.FromSeconds(45), options.HealthTimeout);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("TimeGuard.App.exe")]
    [InlineData(@".\TimeGuard.App.exe")]
    [InlineData("C:\\App\"quoted.exe")]
    [InlineData("C:\\App\r\n.exe")]
    public void Invalid_executable_path_is_rejected(string path)
    {
        var options = new AgentOptions { ExecutablePath = path };

        var exception = Assert.Throws<ArgumentException>(() => options.Validate());
        Assert.Equal(nameof(AgentOptions.ExecutablePath), exception.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3601)]
    public void Invalid_check_interval_is_rejected(int seconds)
    {
        var options = new AgentOptions { CheckInterval = TimeSpan.FromSeconds(seconds) };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
        Assert.Equal(nameof(AgentOptions.CheckInterval), exception.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3601)]
    public void Invalid_restart_delay_is_rejected(int seconds)
    {
        var options = new AgentOptions { RestartDelay = TimeSpan.FromSeconds(seconds) };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
        Assert.Equal(nameof(AgentOptions.RestartDelay), exception.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3601)]
    public void Invalid_health_timeout_is_rejected(int seconds)
    {
        var options = new AgentOptions { HealthTimeout = TimeSpan.FromSeconds(seconds) };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
        Assert.Equal(nameof(AgentOptions.HealthTimeout), exception.ParamName);
    }
}
