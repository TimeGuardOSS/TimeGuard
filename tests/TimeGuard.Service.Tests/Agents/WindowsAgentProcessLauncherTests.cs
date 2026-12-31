using TimeGuard.Service.Agents;

namespace TimeGuard.Service.Tests.Agents;

public sealed class WindowsAgentProcessLauncherTests
{
    [Fact]
    public void BuildCommandLine_quotes_and_trims_executable_path()
    {
        var commandLine = WindowsAgentProcessLauncher.BuildCommandLine(
            @"  C:\Program Files\TimeGuard\TimeGuard.App.exe  ");

        Assert.Equal("\"C:\\Program Files\\TimeGuard\\TimeGuard.App.exe\"", commandLine);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("C:\\App\"quoted.exe")]
    [InlineData("C:\\App\r\n.exe")]
    public void BuildCommandLine_rejects_invalid_path(string path)
    {
        Assert.Throws<ArgumentException>(() => WindowsAgentProcessLauncher.BuildCommandLine(path));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void TryLaunch_rejects_non_positive_session_without_windows_call(int sessionId)
    {
        var launcher = new WindowsAgentProcessLauncher();

        var launched = launcher.TryLaunch(sessionId, @"C:\App\TimeGuard.App.exe", out var errorCode);

        Assert.False(launched);
        Assert.Equal(87, errorCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("C:\\App\"quoted.exe")]
    public void TryLaunch_rejects_invalid_path_without_windows_call(string path)
    {
        var launcher = new WindowsAgentProcessLauncher();

        var launched = launcher.TryLaunch(2, path, out var errorCode);

        Assert.False(launched);
        Assert.Equal(87, errorCode);
    }
}
