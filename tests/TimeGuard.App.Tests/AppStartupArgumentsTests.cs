using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Tests;

public sealed class AppStartupArgumentsTests
{
    [Fact]
    public void No_arguments_start_regular_agent()
    {
        var arguments = AppStartupArguments.Parse(Array.Empty<string>());

        Assert.Equal(AppStartupMode.Agent, arguments.Mode);
    }

    [Fact]
    public void Null_arguments_start_regular_agent()
    {
        var arguments = AppStartupArguments.Parse(null);

        Assert.Equal(AppStartupMode.Agent, arguments.Mode);
    }

    [Fact]
    public void Settings_option_opens_settings()
    {
        var arguments = AppStartupArguments.Parse(new[] { "--settings" });

        Assert.Equal(AppStartupMode.Settings, arguments.Mode);
    }

    [Theory]
    [InlineData("--SETTINGS")]
    [InlineData("--Settings")]
    public void Settings_option_is_case_insensitive(string option)
    {
        var arguments = AppStartupArguments.Parse(new[] { option });

        Assert.Equal(AppStartupMode.Settings, arguments.Mode);
    }

    [Fact]
    public void Unknown_arguments_are_ignored()
    {
        var arguments = AppStartupArguments.Parse(new[] { "--unknown", "value" });

        Assert.Equal(AppStartupMode.Agent, arguments.Mode);
    }

    [Fact]
    public void Settings_option_is_recognized_among_other_arguments()
    {
        var arguments = AppStartupArguments.Parse(new[] { "--unknown", "--settings", "value" });

        Assert.Equal(AppStartupMode.Settings, arguments.Mode);
    }
}
