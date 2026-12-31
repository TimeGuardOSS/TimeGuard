using System.IO.Pipes;
using TimeGuard.Agent;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Client;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Framing;
using TimeGuard.Ipc.Serialization;

namespace TimeGuard.Agent.Tests;

public sealed class PipeAgentServiceTransportTests
{
    [Fact]
    public async Task Sends_request_over_named_pipe_and_reads_response()
    {
        var pipeName = "TimeGuard.Agent.Test." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            var payload = await PipeMessageFraming.ReadAsync(server);
            var request = IpcMessageSerializer.DeserializeRequest(
                payload ?? throw new InvalidOperationException("Клиент закрыл канал без запроса."));
            await PipeMessageFraming.WriteAsync(
                server,
                IpcMessageSerializer.SerializeResponse(IpcResponse.Accepted()));
            return request;
        });

        await using var transport = new PipeAgentServiceTransport(pipeName, connectTimeoutMs: 5_000);
        var response = await transport.SendAsync(new AgentTelemetryRequest
        {
            ForegroundPath = @"C:\Games\game.exe",
            ForegroundSha256 = new string('a', 64),
            ScreenLocked = true,
        });
        var received = await serverTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(response.Success);
        var telemetry = Assert.IsType<AgentTelemetryRequest>(received);
        Assert.Equal(@"C:\Games\game.exe", telemetry.ForegroundPath);
        Assert.Equal(new string('a', 64), telemetry.ForegroundSha256);
        Assert.True(telemetry.ScreenLocked);
    }

    [Fact]
    public void Constructor_rejects_null_client()
    {
        Assert.Throws<ArgumentNullException>(
            () => new PipeAgentServiceTransport((IpcPersistentClient)null!));
    }

    [Fact]
    public async Task Dispose_closes_transport_for_subsequent_requests()
    {
        var transport = new PipeAgentServiceTransport(
            "TimeGuard.Agent.Test." + Guid.NewGuid().ToString("N"),
            connectTimeoutMs: 100);
        await transport.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => transport.SendAsync(new StatusRequest()));
    }
}
