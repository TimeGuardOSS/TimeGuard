using System.IO.Pipes;
using Microsoft.Extensions.DependencyInjection;
using TimeGuard.Core;
using TimeGuard.Cli.Ipc;
using TimeGuard.Service.Hosting;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Security;
using TimeGuard.Service.Updates;

namespace TimeGuard.Cli.Tests;

public sealed class CliIntegrationTests
{
    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "TimeGuard.Cli.Tests",
                Guid.NewGuid().ToString("N"));
        }

        public string Root { get; }

        public string GetPath(params string[] parts)
        {
            var allParts = new string[parts.Length + 1];
            allParts[0] = Root;
            parts.CopyTo(allParts, 1);
            return Path.Combine(allParts);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (IOException)
            {
                // Временный каталог мог остаться заблокированным — это не ошибка теста.
            }
            catch (UnauthorizedAccessException)
            {
                // То же самое для прав доступа.
            }
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; } = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class UpToDateUpdateReleaseClient : IUpdateReleaseClient
    {
        public Task<UpdateReleaseLookup> GetLatestAsync(
            SemanticVersion currentVersion,
            CancellationToken cancellationToken) =>
            Task.FromResult(new UpdateReleaseLookup());
    }

    private sealed class FakeClientIdentityProvider : IClientIdentityProvider
    {
        public ClientIdentity Identity { get; set; } = Child;

        public static ClientIdentity Admin => new(
            @"TESTPC\TestAdmin",
            "S-1-5-21-1000-2000-3000-500",
            SessionId: 1,
            IsAdministrator: true);

        public static ClientIdentity Child => new(
            @"TESTPC\TestChild",
            "S-1-5-21-1000-2000-3000-1001",
            SessionId: 1,
            IsAdministrator: false);

        public ClientIdentity Resolve(NamedPipeServerStream pipe) => Identity;
    }

    [Fact]
    public async Task Cli_CommandsWorkEndToEndOverNamedPipeWithPin()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider();
        var pipeName = "TimeGuard.Cli.Test." + Guid.NewGuid().ToString("N");
        var options = new ServiceHostOptions
        {
            PipeName = pipeName,
            ClientIdentityProvider = identity,
            TimeProvider = new FixedTimeProvider(),
            EnableAgentSupervisor = false,
            UpdateReleaseClient = new UpToDateUpdateReleaseClient(),
            PinOptions = new PinOptions
            {
                Iterations = PinOptions.MinSupportedIterations,
                MaxFailedAttempts = 3,
                LockoutDuration = TimeSpan.FromMinutes(2),
            },
        };

        using var host = ServiceHostFactory.CreateHost([], paths, options);
        await host.StartAsync();
        try
        {
            var client = new PipeIpcClient(pipeName);

            identity.Identity = FakeClientIdentityProvider.Admin;
            var status = await CliTestHarness.RunAsync(client, "status");
            Assert.Equal(CliExitCodes.Success, status.ExitCode);
            Assert.Contains("Логический день: 2026-12-21", status.Output);
            Assert.Contains("PIN: не задан", status.Output);
            Assert.Contains("Пн: 180 мин", status.Output);
            Assert.Contains("[безлимит] C:\\WINDOWS\\EXPLORER.EXE", status.Output);

            identity.Identity = FakeClientIdentityProvider.Child;
            var noPinConfigured = await CliTestHarness.RunAsync(
                client,
                "set-limit",
                "monday",
                "90");
            Assert.Equal(CliExitCodes.ServiceError, noPinConfigured.ExitCode);
            Assert.Contains("access-denied", noPinConfigured.Error);

            identity.Identity = FakeClientIdentityProvider.Admin;
            var initialPin = await CliTestHarness.RunAsync(client, "set-pin", "4826");
            Assert.Equal(CliExitCodes.Success, initialPin.ExitCode);
            Assert.Contains("PIN установлен.", initialPin.Output);
            Assert.Contains("PIN: задан", initialPin.Output);
            Assert.DoesNotContain("4826", initialPin.Output);

            identity.Identity = FakeClientIdentityProvider.Child;
            var missingPin = await CliTestHarness.RunAsync(
                client,
                "set-limit",
                "mon",
                "90");
            Assert.Equal(CliExitCodes.ServiceError, missingPin.ExitCode);
            Assert.Contains("pin-required", missingPin.Error);
            Assert.Contains("--pin <PIN>", missingPin.Error);
            Assert.Empty(missingPin.Output);

            var wrongPin = await CliTestHarness.RunAsync(
                client,
                "set-limit",
                "mon",
                "90",
                "--pin",
                "0000");
            Assert.Equal(CliExitCodes.ServiceError, wrongPin.ExitCode);
            Assert.Contains("pin-invalid", wrongPin.Error);
            Assert.Contains("2", wrongPin.Error);

            var limit = await CliTestHarness.RunAsync(
                client,
                "set-limit",
                "пн",
                "90",
                "--pin=4826");
            Assert.Equal(CliExitCodes.Success, limit.ExitCode);
            Assert.Contains("Лимит сохранён.", limit.Output);
            Assert.Contains("Пн: 90 мин", limit.Output);

            var resetHour = await CliTestHarness.RunAsync(
                client,
                "set-reset-hour",
                "6",
                "--pin",
                "4826");
            Assert.Equal(CliExitCodes.Success, resetHour.ExitCode);
            Assert.Contains("Час сброса сохранён.", resetHour.Output);
            Assert.Contains("Сброс дня: 06:00", resetHour.Output);

            var addForbidden = await CliTestHarness.RunAsync(
                client,
                "add-forbidden",
                @"C:\Games\bad.exe",
                "--pin",
                "4826");
            Assert.Equal(CliExitCodes.Success, addForbidden.ExitCode);
            Assert.Contains("[запрет] C:\\GAMES\\BAD.EXE", addForbidden.Output);

            var removeRule = await CliTestHarness.RunAsync(
                client,
                "remove-rule",
                @"C:\Games\bad.exe",
                "--status",
                "forbidden",
                "--pin",
                "4826");
            Assert.Equal(CliExitCodes.Success, removeRule.ExitCode);
            Assert.Contains("Правило удалено.", removeRule.Output);
            Assert.DoesNotContain("[запрет] C:\\GAMES\\BAD.EXE", removeRule.Output);

            var extra = await CliTestHarness.RunAsync(
                client,
                "grant-extra-time",
                "--pin",
                "4826");
            Assert.Equal(CliExitCodes.Success, extra.ExitCode);
            Assert.Contains("Начислено дополнительное время: 15 мин.", extra.Output);
            Assert.Contains("Бонус за день: 15 мин", extra.Output);
            Assert.Contains("Лимит с бонусом: 1 ч 45 мин", extra.Output);

            identity.Identity = FakeClientIdentityProvider.Admin;
            var invalidNewPin = await CliTestHarness.RunAsync(
                client,
                "set-pin",
                "12ab",
                "--current",
                "4826");
            Assert.Equal(CliExitCodes.ServiceError, invalidNewPin.ExitCode);
            Assert.Contains("invalid-request", invalidNewPin.Error);

            var wrongCurrent = await CliTestHarness.RunAsync(
                client,
                "set-pin",
                "1357",
                "--current",
                "0000");
            Assert.Equal(CliExitCodes.ServiceError, wrongCurrent.ExitCode);
            Assert.Contains("pin-invalid", wrongCurrent.Error);

            var changedPin = await CliTestHarness.RunAsync(
                client,
                "set-pin",
                "1357",
                "--current",
                "4826");
            Assert.Equal(CliExitCodes.Success, changedPin.ExitCode);
            Assert.Contains("PIN изменён.", changedPin.Output);
            Assert.DoesNotContain("1357", changedPin.Output);
            Assert.DoesNotContain("4826", changedPin.Output);

            identity.Identity = FakeClientIdentityProvider.Child;
            var oldPin = await CliTestHarness.RunAsync(
                client,
                "grant-extra-time",
                "--pin",
                "4826");
            Assert.Equal(CliExitCodes.ServiceError, oldPin.ExitCode);
            Assert.Contains("pin-invalid", oldPin.Error);

            var newPin = await CliTestHarness.RunAsync(
                client,
                "grant-extra-time",
                "--pin",
                "1357");
            Assert.Equal(CliExitCodes.Success, newPin.ExitCode);
            Assert.Contains("Бонус за день: 30 мин", newPin.Output);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Agent_probe_sends_telemetry_without_pin_bound_to_sender_session()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var identity = new FakeClientIdentityProvider();
        var pipeName = "TimeGuard.Cli.Test." + Guid.NewGuid().ToString("N");
        var options = new ServiceHostOptions
        {
            PipeName = pipeName,
            ClientIdentityProvider = identity,
            TimeProvider = new FixedTimeProvider(),
            EnableAgentSupervisor = false,
            UpdateReleaseClient = new UpToDateUpdateReleaseClient(),
            PinOptions = new PinOptions
            {
                Iterations = PinOptions.MinSupportedIterations,
            },
        };

        using var host = ServiceHostFactory.CreateHost([], paths, options);
        await host.StartAsync();
        try
        {
            var client = new PipeIpcClient(pipeName);

            identity.Identity = FakeClientIdentityProvider.Admin;
            var pin = await CliTestHarness.RunAsync(client, "set-pin", "4826");
            Assert.Equal(CliExitCodes.Success, pin.ExitCode);

            identity.Identity = FakeClientIdentityProvider.Child with { SessionId = 4 };
            var hash = new string('A', 64);
            var probe = await CliTestHarness.RunAsync(
                client,
                "agent-probe",
                @"C:\Games\game.exe",
                "--sha256",
                hash,
                "--locked");

            Assert.Equal(CliExitCodes.Success, probe.ExitCode);
            Assert.Empty(probe.Error);
            Assert.Contains("Телеметрия агента отправлена.", probe.Output);

            var store = host.Services.GetRequiredService<IAgentTelemetryStore>();
            var report = Assert.Single(store.GetFreshReports());
            Assert.Equal(4, report.SessionId);
            Assert.Equal(@"C:\GAMES\GAME.EXE", report.ForegroundPath);
            Assert.Equal(hash.ToLowerInvariant(), report.ForegroundSha256);
            Assert.True(report.ScreenLocked);
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
