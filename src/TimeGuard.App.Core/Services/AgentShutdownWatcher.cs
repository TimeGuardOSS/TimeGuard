using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Waits for a shutdown request from the installer or uninstaller. The named event
/// exists only while a setup operation is stopping agents, so the watcher retries
/// opening it until the event appears or the watcher is disposed.
/// </summary>
public sealed class AgentShutdownWatcher : IDisposable
{
    private readonly IAgentShutdownEventSource _eventSource;
    private readonly Action _onShutdownRequested;
    private readonly TimeSpan _retryInterval;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Task _task;
    private int _disposed;
    private int _shutdownSignaled;

    public AgentShutdownWatcher(
        IAgentShutdownEventSource eventSource,
        Action onShutdownRequested,
        TimeSpan? retryInterval = null)
    {
        _eventSource = eventSource ?? throw new ArgumentNullException(nameof(eventSource));
        _onShutdownRequested = onShutdownRequested ?? throw new ArgumentNullException(nameof(onShutdownRequested));
        _retryInterval = retryInterval ?? TimeSpan.FromMilliseconds(500);
        if (_retryInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(retryInterval),
                "The retry interval must be positive.");
        }

        _task = Task.Run(() => RunAsync(_cancellation.Token));
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var signal = _eventSource.TryOpen();
                if (signal is not null)
                {
                    using (signal)
                    {
                        if (await WaitForSignalAsync(signal, cancellationToken).ConfigureAwait(false)
                            && Volatile.Read(ref _disposed) == 0
                            && Interlocked.Exchange(ref _shutdownSignaled, 1) == 0)
                        {
                            _onShutdownRequested();
                        }
                    }

                    return;
                }

                await Task.Delay(_retryInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal disposal of the watcher.
        }
        catch (Exception ex)
        {
            // Shutdown coordination must never crash the agent application.
            Debug.WriteLine($"TimeGuard: shutdown watcher failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static async Task<bool> WaitForSignalAsync(
        WaitHandle signal,
        CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var signalRegistration = ThreadPool.RegisterWaitForSingleObject(
            signal,
            (_, timedOut) => completion.TrySetResult(!timedOut),
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: true);
        try
        {
            using var cancellationRegistration = cancellationToken.Register(
                () => completion.TrySetCanceled(cancellationToken));
            return await completion.Task.ConfigureAwait(false);
        }
        finally
        {
            signalRegistration.Unregister(null);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cancellation.Cancel();
        _ = _task.ContinueWith(
            _ => _cancellation.Dispose(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
