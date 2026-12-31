namespace TimeGuard.Core.Tests;

public sealed class SystemApplicationPolicyTests
{
    [Theory]
    [InlineData(@"C:\Windows\explorer.exe")]
    [InlineData(@"C:\Windows\System32\RuntimeBroker.exe")]
    [InlineData(@"C:\Windows\SystemApps\Microsoft.Windows.Search_cw5n1h2txyewy\SearchApp.exe")]
    [InlineData(@"C:\Windows\System32\svchost.exe")]
    [InlineData(@"C:/Windows/System32/SVCHOST.EXE")]
    [InlineData(@"C:\Windows\System32\mobsync.exe")]
    [InlineData(@"C:\Windows\System32\SmartScreen.exe")]
    [InlineData(@"C:\Windows\System32\userinit.exe")]
    [InlineData(@"C:\Windows\System32\wlrmdr.exe")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18.26110.10-0\DefenderSessionHelper.exe")]
    [InlineData(@"C:\Windows\SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartMenuExperienceHost.exe")]
    [InlineData(@"C:\Windows\SystemApps\SomeFutureShell\ShellHost.exe")]
    public void System_applications_are_recognized(string path)
    {
        Assert.True(SystemApplicationPolicy.IsSystemApplication(path));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\notepad.exe")]
    [InlineData(@"C:\Windows\write.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2210.0.0_x64__8wekyb3d8bbwe\Calculator.exe")]
    [InlineData(@"C:\Program Files\Microsoft\Edge\Application\msedge.exe")]
    [InlineData(@"C:\Games\svchost.exe")]
    [InlineData(@"C:\Games\explorer.exe")]
    [InlineData(@"C:\Games\mobsync.exe")]
    [InlineData(@"C:\Games\DefenderSessionHelper.exe")]
    [InlineData(@"C:\WindowsApps\svchost.exe")]
    [InlineData(@"C:\Games\game.exe")]
    [InlineData("")]
    [InlineData(null)]
    public void User_and_store_applications_are_not_system(string? path)
    {
        Assert.False(SystemApplicationPolicy.IsSystemApplication(path));
    }

    [Theory]
    [InlineData("svchost.exe")]
    [InlineData(@"relative\svchost.exe")]
    [InlineData(@"C:\Windows\..\Games\svchost.exe")]
    public void Relative_or_escaping_paths_are_not_system(string path)
    {
        Assert.False(SystemApplicationPolicy.IsSystemApplication(path));
    }

    [Fact]
    public void Custom_system_root_is_respected()
    {
        const string customRoot = @"D:\Win";

        Assert.True(SystemApplicationPolicy.IsSystemApplication(
            @"D:\Win\System32\svchost.exe",
            customRoot));
        Assert.True(SystemApplicationPolicy.IsSystemApplication(
            @"D:\Win\explorer.exe",
            customRoot));
        Assert.False(SystemApplicationPolicy.IsSystemApplication(
            @"D:\Win\System32\notepad.exe",
            customRoot));
        Assert.False(SystemApplicationPolicy.IsSystemApplication(
            @"C:\Windows\System32\svchost.exe",
            customRoot));
    }

    [Fact]
    public void Empty_system_root_does_not_throw()
    {
        Assert.False(SystemApplicationPolicy.IsSystemApplication(@"C:\Windows\System32\svchost.exe", " "));
    }
}
