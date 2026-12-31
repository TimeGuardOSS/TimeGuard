using TimeGuard.Agent;
using TimeGuard.Agent.Interop;

namespace TimeGuard.Agent.Tests.Interop;

public sealed class WindowsForegroundApplicationSourceTests
{
    [Fact]
    public void Returns_path_and_hash_for_foreground_process()
    {
        var api = new FakeWindowsForegroundApplicationApi
        {
            ForegroundProcessId = 42,
            ProcessPath = @"  C:\Games\game.exe  ",
        };
        var hash = new FakeExecutableHashProvider
        {
            Sha256 = new string('A', 64),
        };
        var source = new WindowsForegroundApplicationSource(api, hash);

        var application = source.GetForegroundApplication();

        Assert.NotNull(application);
        Assert.Equal(@"C:\Games\game.exe", application.ExecutablePath);
        Assert.Equal(new string('A', 64), application.Sha256);
        Assert.Equal(42, application.ProcessId);
        Assert.Equal([42], api.PathRequests);
        Assert.Equal([@"C:\Games\game.exe"], hash.Requests);
    }

    [Fact]
    public void Returns_application_without_hash_when_hash_unavailable()
    {
        var api = new FakeWindowsForegroundApplicationApi
        {
            ForegroundProcessId = 7,
            ProcessPath = @"C:\Apps\player.exe",
        };
        var hash = new FakeExecutableHashProvider { Sha256 = null };
        var source = new WindowsForegroundApplicationSource(api, hash);

        var application = source.GetForegroundApplication();

        Assert.NotNull(application);
        Assert.Equal(@"C:\Apps\player.exe", application.ExecutablePath);
        Assert.Null(application.Sha256);
        Assert.Equal(7, application.ProcessId);
    }

    [Fact]
    public void Returns_null_when_no_foreground_window()
    {
        var api = new FakeWindowsForegroundApplicationApi { ForegroundProcessId = null };
        var hash = new FakeExecutableHashProvider();
        var source = new WindowsForegroundApplicationSource(api, hash);

        Assert.Null(source.GetForegroundApplication());
        Assert.Empty(api.PathRequests);
        Assert.Empty(hash.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Returns_null_for_invalid_foreground_process_id(int processId)
    {
        var api = new FakeWindowsForegroundApplicationApi { ForegroundProcessId = processId };
        var source = new WindowsForegroundApplicationSource(api, new FakeExecutableHashProvider());

        Assert.Null(source.GetForegroundApplication());
        Assert.Empty(api.PathRequests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Returns_null_when_process_path_unavailable(string? path)
    {
        var api = new FakeWindowsForegroundApplicationApi
        {
            ForegroundProcessId = 42,
            ProcessPath = path,
        };
        var hash = new FakeExecutableHashProvider();
        var source = new WindowsForegroundApplicationSource(api, hash);

        Assert.Null(source.GetForegroundApplication());
        Assert.Equal([42], api.PathRequests);
        Assert.Empty(hash.Requests);
    }

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        Assert.Throws<ArgumentNullException>(
            () => new WindowsForegroundApplicationSource(null!, new FakeExecutableHashProvider()));
        Assert.Throws<ArgumentNullException>(
            () => new WindowsForegroundApplicationSource(new FakeWindowsForegroundApplicationApi(), null!));
    }
}
