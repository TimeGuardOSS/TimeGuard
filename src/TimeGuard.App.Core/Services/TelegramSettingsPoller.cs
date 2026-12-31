namespace TimeGuard.App.Core.Services;

/// <summary>
/// Периодическое обновление снимка Telegram-настроек, пока раздел Telegram открыт.
/// Управляет только таймером и отменой; условие необходимости опроса и само
/// обновление передаются владельцем.
/// </summary>
internal sealed class TelegramSettingsPoller : IDisposable
{
    private readonly TimeSpan _interval;
    private readonly TimeProvider _timeProvider;
    private readonly Func<bool> _shouldPoll;
    private readonly Action _beforeRefresh;
    private readonly Func<CancellationToken, Task> _refresh;
    private CancellationTokenSource? _cancellation;
    private Task? _loopTask;
    private bool _disposed;

    internal Task? LoopTask => _loopTask;

    public TelegramSettingsPoller(
        TimeSpan interval,
        TimeProvider timeProvider,
        Func<bool> shouldPoll,
        Action beforeRefresh,
        Func<CancellationToken, Task> refresh)
    {
        _interval = interval;
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _shouldPoll = shouldPoll ?? throw new ArgumentNullException(nameof(shouldPoll));
        _beforeRefresh = beforeRefresh ?? throw new ArgumentNullException(nameof(beforeRefresh));
        _refresh = refresh ?? throw new ArgumentNullException(nameof(refresh));
    }

    public void Update()
    {
        if (_disposed || !_shouldPoll())
        {
            Stop();
            return;
        }

        if (_cancellation is not null)
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _loopTask = RunLoopAsync(cancellation);
    }

    public void Stop()
    {
        var cancellation = _cancellation;
        _cancellation = null;
        if (cancellation is null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Цикл опроса уже завершился и освободил источник отмены.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    private async Task RunLoopAsync(CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(_interval, _timeProvider, token).ConfigureAwait(true);
                if (token.IsCancellationRequested)
                {
                    break;
                }

                _beforeRefresh();
                if (!_shouldPoll())
                {
                    break;
                }

                await _refresh(token).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // Остановка опроса при смене раздела, закрытии окна или изменении снимка — штатный сценарий.
        }
        catch (Exception ex)
        {
            // Фоновый опрос не должен оставлять необработанную задачу и ронять приложение.
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: ошибка фонового опроса настроек Telegram: {ex}");
        }
        finally
        {
            if (ReferenceEquals(_cancellation, cancellation))
            {
                _cancellation = null;
            }

            cancellation.Dispose();
        }
    }
}
