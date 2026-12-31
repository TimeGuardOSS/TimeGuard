using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class WindowsForegroundAppProviderTests
{
    private const string Game = @"C:\Games\game.exe";

    [Fact]
    public void GetForegroundApp_returns_current_session_window_process_and_path()
    {
        var api = new FakeWindowsForegroundApi
        {
            CurrentSessionId = 1,
            ForegroundProcessId = 42,
            ProcessPath = Game,
        };
        var provider = new WindowsForegroundAppProvider(api);

        var info = provider.GetForegroundApp(1);

        Assert.NotNull(info);
        Assert.Equal(1, info.SessionId);
        Assert.Equal(42, info.ProcessId);
        Assert.Equal(Game, info.ExecutablePath);
        Assert.Null(info.Sha256);
        Assert.Equal(1, api.ForegroundCalls);
        Assert.Equal([42], api.PathRequests);
    }

    [Fact]
    public void GetForegroundApp_returns_null_for_another_session_without_reading_window()
    {
        var api = new FakeWindowsForegroundApi { CurrentSessionId = 1, ForegroundProcessId = 42 };
        var provider = new WindowsForegroundAppProvider(api);

        var info = provider.GetForegroundApp(2);

        Assert.Null(info);
        Assert.Equal(0, api.ForegroundCalls);
        Assert.Empty(api.PathRequests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-10)]
    public void GetForegroundApp_returns_null_when_foreground_window_is_missing(int? foregroundPid)
    {
        var api = new FakeWindowsForegroundApi
        {
            CurrentSessionId = 1,
            ForegroundProcessId = foregroundPid,
        };
        var provider = new WindowsForegroundAppProvider(api);

        var info = provider.GetForegroundApp(1);

        Assert.Null(info);
        Assert.Equal(1, api.ForegroundCalls);
        Assert.Empty(api.PathRequests);
    }

    [Fact]
    public void GetForegroundApp_keeps_info_when_process_path_is_unavailable()
    {
        var api = new FakeWindowsForegroundApi
        {
            CurrentSessionId = 1,
            ForegroundProcessId = 42,
            ProcessPath = null,
        };
        var provider = new WindowsForegroundAppProvider(api);

        var info = provider.GetForegroundApp(1);

        Assert.NotNull(info);
        Assert.Equal(42, info.ProcessId);
        Assert.Null(info.ExecutablePath);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GetForegroundApp_rejects_invalid_session_id(int sessionId)
    {
        var provider = new WindowsForegroundAppProvider(new FakeWindowsForegroundApi());

        Assert.Throws<ArgumentOutOfRangeException>(() => provider.GetForegroundApp(sessionId));
    }

    [Fact]
    public void Internal_constructor_rejects_null_api()
    {
        Assert.Throws<ArgumentNullException>(() => new WindowsForegroundAppProvider((IWindowsForegroundApi)null!));
    }
}
