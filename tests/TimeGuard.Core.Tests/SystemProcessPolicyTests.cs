namespace TimeGuard.Core.Tests;

public sealed class SystemProcessPolicyTests
{
    [Theory]
    [InlineData(@"C:\Windows\System32\csrss.exe")]
    [InlineData(@"C:/Windows/System32/sihost.exe")]
    [InlineData(@"C:\Windows\System32\taskhostw.exe")]
    [InlineData(@"C:\Windows\System32\TextInputHost.exe")]
    [InlineData(@"C:\Windows\System32\conhost.exe")]
    [InlineData(@"C:\Windows\system32\svchost.exe")]
    [InlineData(@"C:\Windows\System32\DllHost.exe")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18.26110.10-0\DefenderSessionHelper.exe")]
    [InlineData("winlogon.exe")]
    public void System_process_names_are_recognized(string path)
    {
        Assert.True(SystemProcessPolicy.IsSystemProcessName(path));
        Assert.True(SystemProcessPolicy.IsSystemProcess(path, owner: null));
    }

    [Theory]
    [InlineData("SYSTEM")]
    [InlineData("LocalSystem")]
    [InlineData(@"NT AUTHORITY\SYSTEM")]
    [InlineData(@"TESTPC\LocalSystem")]
    [InlineData(@"NT SERVICE\TrustedInstaller")]
    public void System_owner_is_recognized(string owner)
    {
        Assert.True(SystemProcessPolicy.IsSystemOwner(owner));
        Assert.True(SystemProcessPolicy.IsSystemProcess(@"C:\Apps\app.exe", owner));
    }

    [Theory]
    [InlineData(@"C:\Games\game.exe", @"TESTPC\Child")]
    [InlineData(@"C:\Program Files\Microsoft OneDrive\OneDrive.exe", @"TESTPC\Child")]
    [InlineData(@"C:\Windows\System32\notepad.exe", null)]
    [InlineData(null, @"TESTPC\Child")]
    public void Normal_user_process_is_not_system(string? path, string? owner)
    {
        Assert.False(SystemProcessPolicy.IsSystemProcess(path, owner));
    }

    [Fact]
    public void Defender_platform_helper_is_ignored_even_under_user_owner()
    {
        const string helper = @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18.26110.10-0\DefenderSessionHelper.exe";

        Assert.True(SystemProcessPolicy.IsSystemProcess(helper, @"DESKTOP\TestChild"));
    }

    [Fact]
    public void Snapshot_process_overload_uses_path_and_owner()
    {
        var systemProcess = new RunningProcess(10, 1, 1, @"C:\Windows\System32\sihost.exe", null, null, @"TESTPC\Child");
        var userProcess = new RunningProcess(11, 1, 1, @"C:\Games\game.exe", null, null, @"TESTPC\Child");

        Assert.True(SystemProcessPolicy.IsSystemProcess(systemProcess));
        Assert.False(SystemProcessPolicy.IsSystemProcess(userProcess));
        Assert.Throws<ArgumentNullException>(() => SystemProcessPolicy.IsSystemProcess((RunningProcess)null!));
    }
}
