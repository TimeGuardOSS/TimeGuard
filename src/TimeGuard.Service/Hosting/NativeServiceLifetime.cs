using Microsoft.Extensions.Hosting;

namespace TimeGuard.Service.Hosting;

/// <summary>
/// Жизненный цикл Generic Host внутри процесса, запущенного ранним диспетчером SCM.
/// Сообщает диспетчеру о готовности хоста и запрашивает штатную остановку по
/// сигналу STOP/SHUTDOWN. Не использует System.ServiceProcess.ServiceBase.
/// </summary>
internal sealed class NativeServiceLifetime : IHostLifetime
{
    private readonly ServiceHostBridge _bridge;
    private readonly object _sync = new();
    private IHostApplicationLifetime? _applicationLifetime;
    private int _monitorStarted;

    public NativeServiceLifetime(ServiceHostBridge bridge)
    {
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
    }

    public void AttachHost(
        IHostApplicationLifetime applicationLifetime,
        HostOptions options)
    {
        ArgumentNullException.ThrowIfNull(applicationLifetime);
        ArgumentNullException.ThrowIfNull(options);

        lock (_sync)
        {
            _applicationLifetime = applicationLifetime;
        }

        applicationLifetime.ApplicationStarted.Register(() => _bridge.MarkStarted());
        applicationLifetime.ApplicationStopped.Register(() => _bridge.MarkStopped());
    }

    public Task WaitForStartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _monitorStarted, 1) == 0)
        {
            var monitor = new Thread(MonitorStopRequest)
            {
                IsBackground = true,
                Name = "TimeGuard Stop Monitor",
            };
            monitor.Start();
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    private void MonitorStopRequest()
    {
        while (!_bridge.IsStopRequested && !_bridge.IsStopped && !_bridge.IsHostExited)
        {
            Thread.Sleep(100);
        }

        if (!_bridge.IsStopRequested)
        {
            return;
        }

        IHostApplicationLifetime? lifetime;
        lock (_sync)
        {
            lifetime = _applicationLifetime;
        }

        try
        {
            lifetime?.StopApplication();
        }
        catch (ObjectDisposedException)
        {
            // Хост уже завершён — останавливать нечего.
        }
    }
}
