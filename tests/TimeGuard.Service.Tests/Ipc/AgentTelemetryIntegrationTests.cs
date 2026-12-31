using Microsoft.Extensions.DependencyInjection;
using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Client;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Hosting;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Security;
using TimeGuard.Service.Tests.Updates;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class AgentTelemetryIntegrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Child_can_send_telemetry_without_pin_and_report_expires_after_default_timeout()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var time = new FixedTimeProvider { Now = Now };
        var identity = new FakeClientIdentityProvider
        {
            Identity = FakeClientIdentityProvider.Child with { SessionId = 4 },
        };
        var pipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N");
        var options = new ServiceHostOptions
        {
            PipeName = pipeName,
            ClientIdentityProvider = identity,
            TimeProvider = time,
            EnableAgentSupervisor = false,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
            PinOptions = new PinOptions
            {
                Iterations = PinOptions.MinSupportedIterations,
            },
        };

        using var host = ServiceHostFactory.CreateHost([], paths, options);
        await host.StartAsync();
        try
        {
            var store = host.Services.GetRequiredService<IAgentTelemetryStore>();
            var client = new IpcPipeClient(pipeName);

            var response = await client.SendAsync(new AgentTelemetryRequest
            {
                ForegroundPath = "  c:/games/./game.exe  ",
                ForegroundSha256 = new string('A', 64),
                ForegroundProcessId = 42,
                ScreenLocked = true,
            });

            Assert.True(response.Success, response.ErrorMessage);
            Assert.Null(response.ErrorCode);
            Assert.Null(response.Status);

            var report = Assert.Single(store.GetFreshReports());
            Assert.Equal(4, report.SessionId);
            Assert.Equal(@"C:\GAMES\GAME.EXE", report.ForegroundPath);
            Assert.Equal(new string('a', 64), report.ForegroundSha256);
            Assert.Equal(42, report.ForegroundProcessId);
            Assert.True(report.ScreenLocked);
            Assert.Equal(Now, report.ReceivedAt);

            time.Now = Now + UsageTickPlanner.DefaultAgentTimeout;
            Assert.Single(store.GetFreshReports());

            time.Now = Now + UsageTickPlanner.DefaultAgentTimeout + TimeSpan.FromMilliseconds(1);
            Assert.Empty(store.GetFreshReports());
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Telemetry_rejects_invalid_data_and_sender_without_session()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var time = new FixedTimeProvider { Now = Now };
        var identity = new FakeClientIdentityProvider
        {
            Identity = FakeClientIdentityProvider.Child,
        };
        var pipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N");
        var options = new ServiceHostOptions
        {
            PipeName = pipeName,
            ClientIdentityProvider = identity,
            TimeProvider = time,
            EnableAgentSupervisor = false,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
        };

        using var host = ServiceHostFactory.CreateHost([], paths, options);
        await host.StartAsync();
        try
        {
            var store = host.Services.GetRequiredService<IAgentTelemetryStore>();
            var client = new IpcPipeClient(pipeName);

            var relativePath = await client.SendAsync(new AgentTelemetryRequest
            {
                ForegroundPath = "relative.exe",
            });
            Assert.Equal(IpcErrorCodes.InvalidRequest, relativePath.ErrorCode);

            var badHash = await client.SendAsync(new AgentTelemetryRequest
            {
                ForegroundPath = @"C:\Games\game.exe",
                ForegroundSha256 = "not-a-hash",
            });
            Assert.Equal(IpcErrorCodes.InvalidRequest, badHash.ErrorCode);

            Assert.Empty(store.GetFreshReports());

            identity.Identity = FakeClientIdentityProvider.Child with { SessionId = null };
            var noSession = await client.SendAsync(new AgentTelemetryRequest
            {
                ForegroundPath = @"C:\Games\game.exe",
            });
            Assert.False(noSession.Success);
            Assert.Equal(IpcErrorCodes.AccessDenied, noSession.ErrorCode);
            Assert.Empty(store.GetFreshReports());

            identity.Identity = FakeClientIdentityProvider.Child with { Sid = null };
            var anonymous = await client.SendAsync(new AgentTelemetryRequest());
            Assert.Equal(IpcErrorCodes.AccessDenied, anonymous.ErrorCode);
            Assert.Empty(store.GetFreshReports());
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
