using TimeGuard.Agent;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent.Tests;

public sealed class UpdateAgentServiceClientTests
{
    private static (AgentServiceClient Client, FakeAgentServiceTransport Transport) Create()
    {
        var transport = new FakeAgentServiceTransport();
        return (new AgentServiceClient(transport), transport);
    }

    [Fact]
    public async Task GetUpdateStatus_sends_update_status_request()
    {
        var (client, transport) = Create();
        var response = IpcResponse.Accepted();
        transport.Handler = _ => response;

        var result = await client.GetUpdateStatusAsync();

        Assert.Same(response, result);
        Assert.IsType<UpdateStatusRequest>(Assert.Single(transport.Requests));
    }

    [Fact]
    public async Task CheckForUpdates_sends_check_request()
    {
        var (client, transport) = Create();
        var response = IpcResponse.Accepted();
        transport.Handler = _ => response;

        var result = await client.CheckForUpdatesAsync();

        Assert.Same(response, result);
        Assert.IsType<CheckForUpdatesRequest>(Assert.Single(transport.Requests));
    }

    [Fact]
    public async Task SetUpdateAutoCheck_passes_enabled_value_and_cancellation_token()
    {
        var (client, transport) = Create();
        using var cts = new CancellationTokenSource();

        await client.SetUpdateAutoCheckAsync(false, cts.Token);
        await client.SetUpdateAutoCheckAsync(true);

        var first = Assert.IsType<SetUpdateAutoCheckRequest>(transport.Requests[0]);
        Assert.False(first.Enabled);
        Assert.Equal(cts.Token, transport.Tokens[0]);

        var second = Assert.IsType<SetUpdateAutoCheckRequest>(transport.Requests[1]);
        Assert.True(second.Enabled);
        Assert.Equal(2, transport.Requests.Count);
    }
}
