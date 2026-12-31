using Microsoft.Extensions.Logging;
using TimeGuard.Service.Enforcement;

namespace TimeGuard.Service.Tests.Enforcement;

public sealed class WindowsWindowCloserTests
{
    [Fact]
    public void CloseWindows_posts_wm_close_only_to_matching_process_windows()
    {
        var first = new IntPtr(0x101);
        var second = new IntPtr(0x102);
        var third = new IntPtr(0x103);
        var api = new FakeWindowsWindowApi { Windows = [first, second, third] };
        api.ProcessIds[first] = 100;
        api.ProcessIds[second] = 200;
        api.ProcessIds[third] = 100;
        api.FailedWindows.Add(third);
        api.ErrorCodes[third] = 5;
        var logger = new RecordingLogger<WindowsWindowCloser>();
        var closer = new WindowsWindowCloser(api, logger);

        var result = closer.CloseWindows(100);

        Assert.Equal(new WindowCloseResult(2, 1, 1), result);
        Assert.True(result.HasFailures);
        Assert.Equal([first, third], api.PostRequests);
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("WM_CLOSE", warning.Message);
        Assert.Contains("5", warning.Message);
        Assert.Contains("100", warning.Message);
    }

    [Fact]
    public void CloseWindows_skips_null_windows_and_returns_empty_when_nothing_matches()
    {
        var api = new FakeWindowsWindowApi { Windows = [IntPtr.Zero, new IntPtr(0x201)] };
        api.ProcessIds[new IntPtr(0x201)] = 200;
        var closer = new WindowsWindowCloser(api);

        var result = closer.CloseWindows(100);

        Assert.Equal(WindowCloseResult.Empty, result);
        Assert.False(result.HasFailures);
        Assert.Empty(api.PostRequests);
    }

    [Fact]
    public void Enumeration_failure_is_logged_and_reported_as_failure()
    {
        var api = new FakeWindowsWindowApi { ThrowOnEnumerate = true };
        var logger = new RecordingLogger<WindowsWindowCloser>();
        var closer = new WindowsWindowCloser(api, logger);

        var result = closer.CloseWindows(100);

        Assert.Equal(new WindowCloseResult(0, 0, 1), result);
        Assert.Contains(logger.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Exception is InvalidOperationException);
    }

    [Fact]
    public void Window_pid_lookup_failure_does_not_abort_other_windows()
    {
        var broken = new IntPtr(0x301);
        var good = new IntPtr(0x302);
        var api = new FakeWindowsWindowApi { Windows = [broken, good] };
        api.ProcessIdHandler = window =>
            window == broken ? throw new InvalidOperationException("lookup failed") : 100;
        var logger = new RecordingLogger<WindowsWindowCloser>();
        var closer = new WindowsWindowCloser(api, logger);

        var result = closer.CloseWindows(100);

        Assert.Equal(new WindowCloseResult(1, 1, 1), result);
        Assert.Equal([good], api.PostRequests);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }


    [Fact]
    public void Cross_session_process_without_local_windows_starts_session_helper()
    {
        var api = new FakeWindowsWindowApi
        {
            CurrentSessionId = 0,
            DefaultProcessSession = 2,
            Windows = [new IntPtr(0x401)],
        };
        api.ProcessIds[new IntPtr(0x401)] = 200;
        var logger = new RecordingLogger<WindowsWindowCloser>();
        var closer = new WindowsWindowCloser(api, logger);

        var result = closer.CloseWindows(100);

        Assert.Equal(new WindowCloseResult(0, 0, 0, HelperStarted: true), result);
        Assert.Equal([(2, 100)], api.HelperRequests);
        Assert.Empty(api.PostRequests);
        Assert.Contains(logger.Entries, entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("помощнику")
            && entry.Message.Contains("100"));
    }

    [Fact]
    public void Same_session_process_without_windows_does_not_start_helper()
    {
        var api = new FakeWindowsWindowApi
        {
            CurrentSessionId = 1,
            DefaultProcessSession = 1,
        };
        var closer = new WindowsWindowCloser(api);

        var result = closer.CloseWindows(100);

        Assert.Equal(WindowCloseResult.Empty, result);
        Assert.Empty(api.HelperRequests);
    }

    [Fact]
    public void Unknown_target_session_does_not_start_helper()
    {
        var api = new FakeWindowsWindowApi
        {
            CurrentSessionId = 0,
            DefaultProcessSession = null,
        };
        var closer = new WindowsWindowCloser(api);

        var result = closer.CloseWindows(100);

        Assert.Equal(WindowCloseResult.Empty, result);
        Assert.Empty(api.HelperRequests);
    }

    [Fact]
    public void Local_windows_prevent_helper_launch_even_in_other_session()
    {
        var window = new IntPtr(0x501);
        var api = new FakeWindowsWindowApi
        {
            CurrentSessionId = 0,
            DefaultProcessSession = 2,
            Windows = [window],
        };
        api.ProcessIds[window] = 100;
        var closer = new WindowsWindowCloser(api);

        var result = closer.CloseWindows(100);

        Assert.Equal(new WindowCloseResult(1, 1, 0), result);
        Assert.Empty(api.HelperRequests);
    }

    [Fact]
    public void Helper_launch_failure_is_logged_as_warning_and_failure()
    {
        var api = new FakeWindowsWindowApi
        {
            CurrentSessionId = 0,
            DefaultProcessSession = 2,
            HelperSucceeds = false,
            HelperErrorCode = 1314,
        };
        var logger = new RecordingLogger<WindowsWindowCloser>();
        var closer = new WindowsWindowCloser(api, logger);

        var result = closer.CloseWindows(100);

        Assert.Equal(new WindowCloseResult(0, 0, 1), result);
        Assert.Equal([(2, 100)], api.HelperRequests);
        Assert.Contains(logger.Entries, entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("помощника")
            && entry.Message.Contains("1314")
            && entry.Message.Contains("100"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Invalid_process_id_is_rejected(int pid)
    {
        var closer = new WindowsWindowCloser(new FakeWindowsWindowApi());

        Assert.Throws<ArgumentOutOfRangeException>(() => closer.CloseWindows(pid));
    }

    [Fact]
    public void Internal_constructor_rejects_null_api()
    {
        Assert.Throws<ArgumentNullException>(() => new WindowsWindowCloser((IWindowsWindowApi)null!));
    }
}
