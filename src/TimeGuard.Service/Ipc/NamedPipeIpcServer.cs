using System.Collections.Concurrent;
using System.IO.Pipes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TimeGuard.Ipc;
using TimeGuard.Service.Logging;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Сервер именованного канала службы TimeGuard. Принимает подключения, создаёт
/// слушающие экземпляры канала, запускает обработку каждого клиента через
/// <see cref="IpcClientConnection"/> и корректно завершает активные соединения
/// при остановке службы.
/// </summary>
public sealed class NamedPipeIpcServer : BackgroundService
{
    private readonly IpcServerOptions _options;
    private readonly IpcClientConnection _clientConnection;
    private readonly ILogger<NamedPipeIpcServer> _logger;
    private readonly LogThrottle _logThrottle = new();
    private readonly ConcurrentDictionary<long, Task> _clients = new();
    private readonly ConcurrentDictionary<long, NamedPipeServerStream> _clientPipes = new();
    private readonly TaskCompletionSource _ready =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private WindowsPipeServerStreamFactory? _windowsPipeFactory;
    private long _clientSequence;

    public NamedPipeIpcServer(
        IpcServerOptions options,
        IpcCommandRouter router,
        IClientIdentityProvider identityProvider,
        ILogger<NamedPipeIpcServer> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(identityProvider);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.PipeName);

        _options = options;
        _clientConnection = new IpcClientConnection(router, identityProvider, logger);
        _logger = logger;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await base.StartAsync(cancellationToken).ConfigureAwait(false);

        // Ждём завершения первой попытки создать слушающий экземпляр канала,
        // чтобы к возврату из StartAsync канал уже был доступен клиентам.
        await _ready.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("IPC-сервер запущен: канал {PipeName}.", _options.PipeName);

        NamedPipeServerStream? listeningPipe = null;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (listeningPipe is null)
                {
                    try
                    {
                        listeningPipe = CreatePipe();
                        _ready.TrySetResult();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Хост не должен зависать на старте из-за временной ошибки:
                        // фоновая служба продолжит повторные попытки создать канал.
                        _ready.TrySetResult();
                        if (_logThrottle.ShouldLog("create-pipe"))
                        {
                            _logger.LogError(
                                ex,
                                "Не удалось создать экземпляр именованного канала {PipeName}.",
                                _options.PipeName);
                        }

                        try
                        {
                            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                        {
                            break;
                        }

                        continue;
                    }
                }

                var pipe = listeningPipe;
                listeningPipe = null;
                try
                {
                    await pipe.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    pipe.Dispose();
                    break;
                }
                catch (ObjectDisposedException) when (stoppingToken.IsCancellationRequested)
                {
                    pipe.Dispose();
                    break;
                }
                catch (IOException ex)
                {
                    pipe.Dispose();
                    if (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }

                    if (_logThrottle.ShouldLog("wait-connection"))
                    {
                        _logger.LogWarning(
                            ex,
                            "Ошибка ожидания подключения к каналу {PipeName}.",
                            _options.PipeName);
                    }

                    continue;
                }

                // Следующий слушающий экземпляр создаём до запуска обработчика: на Unix
                // NamedPipeServerStream разделяет один слушающий сокет между экземплярами
                // и удаляет его, если не осталось ни одного экземпляра. На Windows это
                // обычное резервирование следующего экземпляра канала.
                try
                {
                    listeningPipe = CreatePipe();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (_logThrottle.ShouldLog("create-pipe"))
                    {
                        _logger.LogError(
                            ex,
                            "Не удалось создать следующий экземпляр именованного канала {PipeName}.",
                            _options.PipeName);
                    }
                }

                TrackClient(pipe, stoppingToken);
            }
        }
        finally
        {
            _ready.TrySetCanceled();
            listeningPipe?.Dispose();

            // Закрываем активные каналы, чтобы незавершённые чтения клиентов
            // разблокировались при остановке службы, затем дожидаемся обработчиков.
            foreach (var pipe in _clientPipes.Values)
            {
                try
                {
                    pipe.Dispose();
                }
                catch (ObjectDisposedException)
                {
                    // Канал уже закрыт обработчиком клиента.
                }
            }

            await WaitForClientsAsync().ConfigureAwait(false);
            _logger.LogInformation("IPC-сервер остановлен.");
        }
    }

    private NamedPipeServerStream CreatePipe()
    {
        if (OperatingSystem.IsWindows())
        {
            _windowsPipeFactory ??= new WindowsPipeServerStreamFactory();
            return _windowsPipeFactory.Create(_options.PipeName);
        }

        return new NamedPipeServerStream(
            _options.PipeName,
            PipeDirection.InOut,
            IpcProtocol.MaxServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
    }

    private void TrackClient(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        var id = Interlocked.Increment(ref _clientSequence);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _clientPipes[id] = pipe;
        _clients[id] = completion.Task;
        _ = RunClientAsync(id, pipe, stoppingToken, completion);
    }

    private async Task RunClientAsync(
        long id,
        NamedPipeServerStream pipe,
        CancellationToken stoppingToken,
        TaskCompletionSource completion)
    {
        try
        {
            await _clientConnection.HandleAsync(pipe, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Штатная остановка службы.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Ошибка обработки подключения IPC-клиента.");
        }
        finally
        {
            _clientPipes.TryRemove(id, out _);
            _clients.TryRemove(id, out _);
            completion.TrySetResult();
        }
    }

    private async Task WaitForClientsAsync()
    {
        var tasks = _clients.Values.ToArray();
        if (tasks.Length == 0)
        {
            return;
        }

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Клиенты отменяются при остановке.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Ошибка ожидания завершения IPC-клиентов при остановке.");
        }
    }
}
