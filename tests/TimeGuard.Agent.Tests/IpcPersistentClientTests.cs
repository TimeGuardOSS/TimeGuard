using System.ComponentModel;
using System.IO.Pipes;
using TimeGuard.Agent;
using TimeGuard.Ipc.Client;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Framing;
using TimeGuard.Ipc.Serialization;

namespace TimeGuard.Agent.Tests;

public sealed class IpcPersistentClientTests
{
    private static IpcPersistentClientOptions NewOptions(FixedAgentTimeProvider time, int connectTimeoutMs = 200) =>
        new()
        {
            ConnectTimeoutMs = connectTimeoutMs,
            ReconnectInitialDelay = TimeSpan.FromSeconds(1),
            ReconnectMaxDelay = TimeSpan.FromSeconds(8),
            TimeProvider = time,
        };

    private static Task StartSingleResponseServerAsync(
        NamedPipeServerStream server,
        IpcResponse response) =>
        Task.Run(async () =>
        {
            await using (server)
            {
                await server.WaitForConnectionAsync();
                var payload = await PipeMessageFraming.ReadAsync(server);
                Assert.NotNull(payload);
                _ = IpcMessageSerializer.DeserializeRequest(payload);
                await PipeMessageFraming.WriteAsync(
                    server,
                    IpcMessageSerializer.SerializeResponse(response));
            }
        });

    [Fact]
    public async Task Reuses_single_connection_for_sequential_requests()
    {
        var pipeName = "TimeGuard.IpcPersistent.Test." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var serverTask = Task.Run(async () =>
        {
            var received = new List<IpcRequest>();
            await server.WaitForConnectionAsync();
            for (var i = 0; i < 2; i++)
            {
                var payload = await PipeMessageFraming.ReadAsync(server);
                var request = IpcMessageSerializer.DeserializeRequest(
                    payload ?? throw new InvalidOperationException("Клиент закрыл канал без запроса."));
                received.Add(request);
                var response = request is StatusRequest
                    ? IpcResponse.Ok(AgentTestData.CreateStatus())
                    : IpcResponse.Accepted();
                await PipeMessageFraming.WriteAsync(
                    server,
                    IpcMessageSerializer.SerializeResponse(response));
            }

            return received;
        });

        await using var transport = new PipeAgentServiceTransport(pipeName, connectTimeoutMs: 5_000);
        var telemetry = await transport.SendAsync(new AgentTelemetryRequest
        {
            ForegroundPath = @"C:\Games\game.exe",
            ScreenLocked = false,
        });
        var status = await transport.SendAsync(new StatusRequest());
        var received = await serverTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(telemetry.Success);
        Assert.True(status.Success, status.ErrorMessage);
        Assert.NotNull(status.Status);
        Assert.Collection(
            received,
            request => Assert.IsType<AgentTelemetryRequest>(request),
            request => Assert.IsType<StatusRequest>(request));
    }

    [Fact]
    public async Task Backoff_skips_connection_attempts_until_delay_elapses()
    {
        var pipeName = "TimeGuard.IpcPersistent.Test." + Guid.NewGuid().ToString("N");
        var time = new FixedAgentTimeProvider();
        await using var transport = new PipeAgentServiceTransport(
            new IpcPersistentClient(pipeName, NewOptions(time)));

        var firstFailure = await Record.ExceptionAsync(() => transport.SendAsync(new StatusRequest()));
        Assert.NotNull(firstFailure);
        Assert.True(
            firstFailure is IOException or TimeoutException or UnauthorizedAccessException or Win32Exception,
            firstFailure.ToString());

        var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var serverTask = StartSingleResponseServerAsync(
            server,
            IpcResponse.Ok(AgentTestData.CreateStatus()));

        time.UtcNow += TimeSpan.FromMilliseconds(500);
        await Assert.ThrowsAsync<IOException>(() => transport.SendAsync(new StatusRequest()));
        Assert.False(serverTask.IsCompleted);

        time.UtcNow += TimeSpan.FromMilliseconds(500);
        var response = await transport.SendAsync(new StatusRequest());
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(response.Success, response.ErrorMessage);
    }

    [Fact]
    public async Task Repeated_connection_failures_double_backoff_delay()
    {
        var pipeName = "TimeGuard.IpcPersistent.Test." + Guid.NewGuid().ToString("N");
        var time = new FixedAgentTimeProvider();
        await using var transport = new PipeAgentServiceTransport(
            new IpcPersistentClient(pipeName, NewOptions(time, connectTimeoutMs: 100)));

        await Assert.ThrowsAnyAsync<Exception>(() => transport.SendAsync(new StatusRequest()));

        time.UtcNow += TimeSpan.FromSeconds(1);
        await Assert.ThrowsAnyAsync<Exception>(() => transport.SendAsync(new StatusRequest()));

        var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var serverTask = StartSingleResponseServerAsync(
            server,
            IpcResponse.Ok(AgentTestData.CreateStatus()));

        time.UtcNow += TimeSpan.FromSeconds(1);
        await Assert.ThrowsAsync<IOException>(() => transport.SendAsync(new StatusRequest()));
        Assert.False(serverTask.IsCompleted);

        time.UtcNow += TimeSpan.FromSeconds(1);
        var response = await transport.SendAsync(new StatusRequest());
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(response.Success, response.ErrorMessage);
    }

    [Fact]
    public async Task Reconnects_after_connection_drop_with_backoff()
    {
        var pipeName = "TimeGuard.IpcPersistent.Test." + Guid.NewGuid().ToString("N");
        var time = new FixedAgentTimeProvider();
        await using var transport = new PipeAgentServiceTransport(
            new IpcPersistentClient(pipeName, NewOptions(time)));

        var firstServer = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var firstServerTask = StartSingleResponseServerAsync(
            firstServer,
            IpcResponse.Accepted());
        var firstResponse = await transport.SendAsync(new AgentTelemetryRequest
        {
            ForegroundPath = @"C:\Games\game.exe",
            ScreenLocked = false,
        });
        await firstServerTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(firstResponse.Success);

        var dropFailure = await Record.ExceptionAsync(() => transport.SendAsync(new StatusRequest()));
        Assert.NotNull(dropFailure);
        Assert.True(
            dropFailure is IOException or ObjectDisposedException or InvalidDataException,
            dropFailure.ToString());

        var secondServer = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var secondServerTask = StartSingleResponseServerAsync(
            secondServer,
            IpcResponse.Ok(AgentTestData.CreateStatus()));

        time.UtcNow += TimeSpan.FromMilliseconds(500);
        await Assert.ThrowsAsync<IOException>(() => transport.SendAsync(new StatusRequest()));
        Assert.False(secondServerTask.IsCompleted);

        time.UtcNow += TimeSpan.FromMilliseconds(500);
        var response = await transport.SendAsync(new StatusRequest());
        await secondServerTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(response.Success, response.ErrorMessage);
    }

    [Fact]
    public async Task Backoff_delay_is_capped_by_max_delay()
    {
        var pipeName = "TimeGuard.IpcPersistent.Test." + Guid.NewGuid().ToString("N");
        var time = new FixedAgentTimeProvider();
        await using var transport = new PipeAgentServiceTransport(
            new IpcPersistentClient(
                pipeName,
                new IpcPersistentClientOptions
                {
                    ConnectTimeoutMs = 100,
                    ReconnectInitialDelay = TimeSpan.FromSeconds(1),
                    ReconnectMaxDelay = TimeSpan.FromSeconds(2),
                    TimeProvider = time,
                }));

        await Assert.ThrowsAnyAsync<Exception>(() => transport.SendAsync(new StatusRequest()));

        time.UtcNow += TimeSpan.FromSeconds(1);
        await Assert.ThrowsAnyAsync<Exception>(() => transport.SendAsync(new StatusRequest()));

        time.UtcNow += TimeSpan.FromSeconds(1);
        await Assert.ThrowsAsync<IOException>(() => transport.SendAsync(new StatusRequest()));

        time.UtcNow += TimeSpan.FromSeconds(1);
        await Assert.ThrowsAnyAsync<Exception>(() => transport.SendAsync(new StatusRequest()));

        var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var serverTask = StartSingleResponseServerAsync(
            server,
            IpcResponse.Ok(AgentTestData.CreateStatus()));

        time.UtcNow += TimeSpan.FromSeconds(1);
        await Assert.ThrowsAsync<IOException>(() => transport.SendAsync(new StatusRequest()));
        Assert.False(serverTask.IsCompleted);

        time.UtcNow += TimeSpan.FromSeconds(1);
        var response = await transport.SendAsync(new StatusRequest());
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(response.Success, response.ErrorMessage);
    }

    [Fact]
    public async Task Disposed_client_rejects_requests()
    {
        var client = new IpcPersistentClient("TimeGuard.IpcPersistent.Test." + Guid.NewGuid().ToString("N"));
        await client.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.SendAsync(new StatusRequest()));
    }

    [Fact]
    public async Task Sync_dispose_is_non_blocking_and_rejects_future_requests()
    {
        var client = new IpcPersistentClient(
            "TimeGuard.IpcPersistent.Test." + Guid.NewGuid().ToString("N"));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        client.Dispose();
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), watch.Elapsed.ToString());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.SendAsync(new StatusRequest()));
        client.Dispose();
    }

    [Fact]
    public async Task Dispose_while_request_is_in_flight_closes_pipe_without_deadlock()
    {
        var pipeName = "TimeGuard.IpcPersistent.Test." + Guid.NewGuid().ToString("N");
        var time = new FixedAgentTimeProvider();
        var client = new IpcPersistentClient(pipeName, NewOptions(time, connectTimeoutMs: 5_000));
        using var serverCancellation = new CancellationTokenSource();
        var requestRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync(serverCancellation.Token);
            await PipeMessageFraming.ReadAsync(server, cancellationToken: serverCancellation.Token);
            requestRead.TrySetResult();
            await Task.Delay(Timeout.Infinite, serverCancellation.Token);
        });

        var sendTask = client.SendAsync(new StatusRequest());
        await requestRead.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        client.Dispose();
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), watch.Elapsed.ToString());
        await Assert.ThrowsAnyAsync<Exception>(() => sendTask.WaitAsync(TimeSpan.FromSeconds(5)));

        await serverCancellation.CancelAsync();
        try
        {
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (OperationCanceledException)
        {
        }
    }

    [Fact]
    public void Persistent_client_options_are_validated()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new IpcPersistentClient(
            "TimeGuard.IpcPersistent.Test",
            new IpcPersistentClientOptions { ConnectTimeoutMs = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new IpcPersistentClient(
            "TimeGuard.IpcPersistent.Test",
            new IpcPersistentClientOptions { ReconnectInitialDelay = TimeSpan.Zero }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new IpcPersistentClient(
            "TimeGuard.IpcPersistent.Test",
            new IpcPersistentClientOptions
            {
                ReconnectInitialDelay = TimeSpan.FromSeconds(1),
                ReconnectMaxDelay = TimeSpan.FromMilliseconds(500),
            }));
    }
}
