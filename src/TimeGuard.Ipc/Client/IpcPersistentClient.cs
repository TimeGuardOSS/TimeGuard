using System.IO.Pipes;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Ipc.Client;

/// <summary>
/// Клиент именованного канала с постоянным соединением. Последовательно
/// мультиплексирует запросы через один открытый канал, при обрыве закрывает
/// соединение и переподключается; после неудачной попытки подключения запросы
/// до истечения экспоненциальной задержки завершаются ошибкой без новых попыток.
/// </summary>
public sealed class IpcPersistentClient : IDisposable, IAsyncDisposable
{
    private const int MaxBackoffExponent = 31;

    private readonly string _pipeName;
    private readonly IpcPersistentClientOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _connectionSync = new();
    private NamedPipeClientStream? _connection;
    private int _consecutiveConnectFailures;
    private DateTimeOffset _nextConnectAttemptUtc;
    private int _disposeRequested;

    public IpcPersistentClient(
        string pipeName = IpcProtocol.DefaultPipeName,
        IpcPersistentClientOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        var resolved = options ?? new IpcPersistentClientOptions();
        resolved.Validate();

        _pipeName = pipeName;
        _options = resolved;
        _timeProvider = resolved.TimeProvider;
    }

    public string PipeName => _pipeName;

    /// <summary>Отправляет запрос по постоянному соединению (запросы выполняются по очереди).</summary>
    public async Task<IpcResponse> SendAsync(
        IpcRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _disposeRequested) != 0)
            {
                throw new ObjectDisposedException(nameof(IpcPersistentClient));
            }

            var connection = await GetOrConnectAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var response = await IpcStreamExchange.ExchangeAsync(
                        connection,
                        request,
                        cancellationToken)
                    .ConfigureAwait(false);
                ResetBackoff();
                return response;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Запрос мог быть прерван посреди кадра: соединение больше нельзя
                // использовать для следующего обмена.
                await DropConnectionAsync().ConfigureAwait(false);
                throw;
            }
            catch (Exception ex) when (ex is IOException
                                           or InvalidDataException
                                           or ObjectDisposedException
                                           or System.Text.Json.JsonException)
            {
                await DropConnectionAsync().ConfigureAwait(false);
                if (Volatile.Read(ref _disposeRequested) == 0)
                {
                    RecordConnectionFailure();
                }

                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<NamedPipeClientStream> GetOrConnectAsync(CancellationToken cancellationToken)
    {
        NamedPipeClientStream? existing;
        lock (_connectionSync)
        {
            existing = _connection;
        }

        if (existing is not null)
        {
            return existing;
        }

        var now = _timeProvider.GetUtcNow();
        if (_consecutiveConnectFailures > 0 && now < _nextConnectAttemptUtc)
        {
            throw new IOException(
                "Служба TimeGuard временно недоступна; повторная попытка подключения отложена.");
        }

        var pipe = new NamedPipeClientStream(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(_options.ConnectTimeoutMs, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            pipe.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            pipe.Dispose();
            if (Volatile.Read(ref _disposeRequested) == 0)
            {
                RecordConnectionFailure();
            }

            throw;
        }

        lock (_connectionSync)
        {
            if (Volatile.Read(ref _disposeRequested) != 0)
            {
                pipe.Dispose();
                throw new ObjectDisposedException(nameof(IpcPersistentClient));
            }

            _connection = pipe;
        }

        return pipe;
    }

    private void RecordConnectionFailure()
    {
        if (_consecutiveConnectFailures < MaxBackoffExponent)
        {
            _consecutiveConnectFailures++;
        }

        var delay = ComputeBackoffDelay(_consecutiveConnectFailures);
        _nextConnectAttemptUtc = _timeProvider.GetUtcNow() + delay;
    }

    private void ResetBackoff()
    {
        _consecutiveConnectFailures = 0;
        _nextConnectAttemptUtc = default;
    }

    private TimeSpan ComputeBackoffDelay(int failureCount)
    {
        var maxTicks = _options.ReconnectMaxDelay.Ticks;
        var delayTicks = _options.ReconnectInitialDelay.Ticks;
        for (var i = 1; i < failureCount && delayTicks < maxTicks; i++)
        {
            delayTicks = delayTicks > maxTicks / 2 ? maxTicks : delayTicks * 2;
        }

        return TimeSpan.FromTicks(Math.Min(delayTicks, maxTicks));
    }

    private async ValueTask DropConnectionAsync()
    {
        NamedPipeClientStream? connection;
        lock (_connectionSync)
        {
            connection = _connection;
            _connection = null;
        }

        if (connection is null)
        {
            return;
        }

        try
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard IPC: не удалось закрыть соединение: {ex.GetType().Name}.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeRequested, 1) != 0)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await DropConnectionAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeRequested, 1) != 0)
        {
            return;
        }

        // Не блокируем UI-поток на асинхронном DisposeAsync: закрываем текущий
        // дескриптор синхронно, а незавершённые запросы сами увидят разрыв канала.
        NamedPipeClientStream? connection;
        lock (_connectionSync)
        {
            connection = _connection;
            _connection = null;
        }

        if (connection is null)
        {
            return;
        }

        try
        {
            connection.Dispose();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard IPC: не удалось закрыть соединение: {ex.GetType().Name}.");
        }
    }
}
