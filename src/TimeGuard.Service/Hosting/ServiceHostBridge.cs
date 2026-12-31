namespace TimeGuard.Service.Hosting;

/// <summary>
/// Минимальное состояние обмена между ранним диспетчером SCM и хостом службы.
/// Не зависит от Microsoft.Extensions.Hosting, чтобы не загружать тяжёлые
/// сборки до подключения к диспетчеру служб.
/// </summary>
internal sealed class ServiceHostBridge
{
    private int _started;
    private int _failed;
    private int _stopRequested;
    private int _stopped;
    private int _hostExited;
    private int _exitCode = 1;

    public bool IsStarted => Volatile.Read(ref _started) != 0;

    public bool IsFailed => Volatile.Read(ref _failed) != 0;

    public bool IsStopRequested => Volatile.Read(ref _stopRequested) != 0;

    public bool IsStopped => Volatile.Read(ref _stopped) != 0;

    public bool IsHostExited => Volatile.Read(ref _hostExited) != 0;

    public int ExitCode => Volatile.Read(ref _exitCode);

    public void MarkStarted() => Interlocked.Exchange(ref _started, 1);

    public void RequestStop() => Interlocked.Exchange(ref _stopRequested, 1);

    public void MarkStopped() => Interlocked.Exchange(ref _stopped, 1);

    public void MarkFailed() => Interlocked.Exchange(ref _failed, 1);

    public void MarkHostExited(int exitCode)
    {
        Volatile.Write(ref _exitCode, exitCode);
        Volatile.Write(ref _hostExited, 1);
        if (Volatile.Read(ref _started) == 0)
        {
            Volatile.Write(ref _failed, 1);
        }
    }
}
