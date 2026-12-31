using Microsoft.Extensions.Hosting;
using TimeGuard.Service.Hosting;
using TimeGuard.Service.Paths;

namespace TimeGuard.Service.Tests;

public sealed class NativeServiceLifetimeTests
{
    [Fact]
    public void AttachHost_SignalsStartedAndStoppedThroughBridge()
    {
        var bridge = new ServiceHostBridge();
        var lifetime = new NativeServiceLifetime(bridge);
        using var applicationLifetime = new TestHostApplicationLifetime();

        lifetime.AttachHost(applicationLifetime, new HostOptions());
        Assert.False(bridge.IsStarted);
        Assert.False(bridge.IsStopped);

        applicationLifetime.SignalStarted();
        Assert.True(bridge.IsStarted);
        Assert.False(bridge.IsStopped);

        applicationLifetime.SignalStopped();
        Assert.True(bridge.IsStopped);
    }

    [Fact]
    public async Task StopRequest_StopsApplicationAfterStartWait()
    {
        var bridge = new ServiceHostBridge();
        var lifetime = new NativeServiceLifetime(bridge);
        using var applicationLifetime = new TestHostApplicationLifetime();
        lifetime.AttachHost(applicationLifetime, new HostOptions());

        await lifetime.WaitForStartAsync(CancellationToken.None);
        bridge.RequestStop();

        Assert.True(SpinWait.SpinUntil(
            () => applicationLifetime.IsStopRequested,
            TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task StopRequest_BeforeStartWait_StopsApplication()
    {
        var bridge = new ServiceHostBridge();
        var lifetime = new NativeServiceLifetime(bridge);
        using var applicationLifetime = new TestHostApplicationLifetime();
        lifetime.AttachHost(applicationLifetime, new HostOptions());
        bridge.RequestStop();

        await lifetime.WaitForStartAsync(CancellationToken.None);

        Assert.True(SpinWait.SpinUntil(
            () => applicationLifetime.IsStopRequested,
            TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task StopAsync_CompletesUnlessCancelled()
    {
        var bridge = new ServiceHostBridge();
        var lifetime = new NativeServiceLifetime(bridge);
        await lifetime.StopAsync(CancellationToken.None);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => lifetime.StopAsync(cts.Token));
    }

    [Fact]
    public void Bridge_HostExitBeforeStarted_MarksFailed()
    {
        var bridge = new ServiceHostBridge();

        bridge.MarkHostExited(1);

        Assert.True(bridge.IsHostExited);
        Assert.True(bridge.IsFailed);
        Assert.Equal(1, bridge.ExitCode);
    }

    [Fact]
    public void Bridge_HostExitAfterStarted_DoesNotMarkFailed()
    {
        var bridge = new ServiceHostBridge();
        bridge.MarkStarted();

        bridge.MarkStopped();
        bridge.MarkHostExited(0);

        Assert.True(bridge.IsStarted);
        Assert.True(bridge.IsStopped);
        Assert.False(bridge.IsFailed);
        Assert.Equal(0, bridge.ExitCode);
    }

    [Fact]
    public async Task HostStarter_FailureBeforeStart_MarksBridgeFailed()
    {
        if (!OperatingSystem.IsWindows())
        {
            // На Linux ACL каталога данных не применяется, поэтому нужный сбой
            // инициализации хранилища воспроизводится только на Windows.
            return;
        }

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Root);
        // Файл на месте каталога данных: применение ACL хранилища падает до старта хоста.
        var dataPath = temp.GetPath("data");
        File.WriteAllText(dataPath, "not a directory");
        var paths = new TimeGuardPaths(dataPath);
        var bridge = new ServiceHostBridge();

        await Task.Run(() => HostStarter.Start(Array.Empty<string>(), bridge, paths));

        Assert.True(bridge.IsHostExited);
        Assert.True(bridge.IsFailed);
        Assert.Equal(1, bridge.ExitCode);
    }

    private sealed class TestHostApplicationLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _started = new();
        private readonly CancellationTokenSource _stopping = new();
        private readonly CancellationTokenSource _stopped = new();
        private int _stopRequested;

        public CancellationToken ApplicationStarted => _started.Token;

        public CancellationToken ApplicationStopping => _stopping.Token;

        public CancellationToken ApplicationStopped => _stopped.Token;

        public bool IsStopRequested => Volatile.Read(ref _stopRequested) != 0;

        public void StopApplication()
        {
            Volatile.Write(ref _stopRequested, 1);
            _stopping.Cancel();
        }

        public void SignalStarted() => _started.Cancel();

        public void SignalStopped() => _stopped.Cancel();

        public void Dispose()
        {
            _started.Dispose();
            _stopping.Dispose();
            _stopped.Dispose();
        }
    }
}
