namespace TimeGuard.Core.Tests;

public class PathNormalizerTests
{
    [Theory]
    [InlineData(@"C:\Windows\explorer.exe", @"C:\WINDOWS\EXPLORER.EXE")]
    [InlineData("c:/program files/app/app.exe", @"C:\PROGRAM FILES\APP\APP.EXE")]
    [InlineData(@"  ""C:\Program Files\My App\..\My App\App.exe""  ", @"C:\PROGRAM FILES\MY APP\APP.EXE")]
    [InlineData(@"C:\Windows\\System32\\\notepad.exe", @"C:\WINDOWS\SYSTEM32\NOTEPAD.EXE")]
    [InlineData(@"C:\Windows\System32\..\explorer.exe", @"C:\WINDOWS\EXPLORER.EXE")]
    [InlineData(@"C:\..\..\Windows\explorer.exe", @"C:\WINDOWS\EXPLORER.EXE")]
    [InlineData(@"C:\Windows\System32\.\drivers\etc\hosts", @"C:\WINDOWS\SYSTEM32\DRIVERS\ETC\HOSTS")]
    [InlineData(@"C:\Windows\", @"C:\WINDOWS")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData("C:", @"C:\")]
    [InlineData(@"\Windows\explorer.exe", @"C:\WINDOWS\EXPLORER.EXE")]
    [InlineData(@"\\?\C:\Windows\explorer.exe", @"C:\WINDOWS\EXPLORER.EXE")]
    [InlineData(@"\??\C:\Windows\explorer.exe", @"C:\WINDOWS\EXPLORER.EXE")]
    [InlineData(@"\\?\UNC\server\share\Apps\tool.exe", @"\\SERVER\SHARE\APPS\TOOL.EXE")]
    [InlineData(@"\\Server\Share\Dir\..\App.exe", @"\\SERVER\SHARE\APP.EXE")]
    [InlineData(@"\\server\share", @"\\SERVER\SHARE")]
    public void Normalizes_windows_paths(string input, string expected)
    {
        Assert.Equal(expected, PathNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData(@"%SystemRoot%\explorer.exe", @"C:\WINDOWS\EXPLORER.EXE")]
    [InlineData(@"%windir%/System32/notepad.exe", @"C:\WINDOWS\SYSTEM32\NOTEPAD.EXE")]
    [InlineData(@"%SYSTEMROOT%\System32\cmd.exe", @"C:\WINDOWS\SYSTEM32\CMD.EXE")]
    public void Expands_system_root_variables(string input, string expected)
    {
        Assert.Equal(expected, PathNormalizer.Normalize(input));
    }

    [Fact]
    public void Uses_custom_system_root()
    {
        Assert.Equal(
            @"D:\WIN\EXPLORER.EXE",
            PathNormalizer.Normalize(@"%SystemRoot%\explorer.exe", @"D:\Win"));

        // Путь от корня диска использует диск из SystemRoot, но не каталог SystemRoot.
        Assert.Equal(
            @"D:\EXPLORER.EXE",
            PathNormalizer.Normalize(@"\explorer.exe", @"D:\Win\"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("explorer.exe")]
    [InlineData(@"folder\app.exe")]
    [InlineData(@"\\server")]
    public void Invalid_paths_throw(string input)
    {
        Assert.ThrowsAny<ArgumentException>(() => PathNormalizer.Normalize(input));
    }

    [Fact]
    public void Empty_system_root_throws()
    {
        Assert.ThrowsAny<ArgumentException>(() => PathNormalizer.Normalize(@"C:\Windows\explorer.exe", " "));
    }
}
