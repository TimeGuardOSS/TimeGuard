using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Ipc.Commands;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Tests.Monitoring;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class AgentTelemetryCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    private static (
        AgentTelemetryCommandHandler Handler,
        AgentTelemetryStore Store,
        MonitoringFixedTimeProvider Time,
        FakeSettingsService Settings) CreateHandler()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = new AgentTelemetryStore(new AgentTelemetryOptions(), time);
        var settings = new FakeSettingsService();
        return (new AgentTelemetryCommandHandler(store, settings), store, time, settings);
    }

    [Fact]
    public void Handle_records_report_for_sender_session_without_pin_and_normalizes()
    {
        var (handler, store, _, _) = CreateHandler();
        var identity = FakeClientIdentityProvider.Child with { SessionId = 4 };

        var response = handler.Handle(
            new AgentTelemetryRequest
            {
                ForegroundPath = "  c:/games/./game.exe  ",
                ForegroundSha256 = new string('A', Sha256Hash.HexLength),
                ForegroundProcessId = 42,
                ScreenLocked = true,
            },
            identity);

        Assert.True(response.Success);
        Assert.Null(response.ErrorCode);
        Assert.Null(response.ErrorMessage);
        Assert.Null(response.Status);

        var report = Assert.Single(store.GetFreshReports());
        Assert.Equal(4, report.SessionId);
        Assert.Equal(@"C:\GAMES\GAME.EXE", report.ForegroundPath);
        Assert.Equal(new string('a', Sha256Hash.HexLength), report.ForegroundSha256);
        Assert.Equal(42, report.ForegroundProcessId);
        Assert.True(report.ScreenLocked);
        Assert.Equal(Now, report.ReceivedAt);
    }

    [Fact]
    public void Handle_accepts_empty_report_and_drops_hash_without_foreground_path()
    {
        var (handler, store, _, _) = CreateHandler();

        var withHashOnly = handler.Handle(
            new AgentTelemetryRequest
            {
                ForegroundSha256 = new string('B', Sha256Hash.HexLength),
                ScreenLocked = false,
            },
            FakeClientIdentityProvider.Child);
        var empty = handler.Handle(new AgentTelemetryRequest(), FakeClientIdentityProvider.Child);

        Assert.True(withHashOnly.Success);
        Assert.True(empty.Success);
        var report = Assert.Single(store.GetFreshReports());
        Assert.Equal(FakeClientIdentityProvider.Child.SessionId, report.SessionId);
        Assert.Null(report.ForegroundPath);
        Assert.Null(report.ForegroundSha256);
        Assert.Null(report.ForegroundProcessId);
        Assert.False(report.ScreenLocked);
    }

    [Fact]
    public void Handle_replaces_previous_report_of_the_same_session_only()
    {
        var (handler, store, time, _) = CreateHandler();
        var first = FakeClientIdentityProvider.Child with { SessionId = 1 };
        var second = FakeClientIdentityProvider.Child with { SessionId = 2 };

        handler.Handle(
            new AgentTelemetryRequest { ForegroundPath = @"C:\Games\first.exe" },
            first);
        handler.Handle(
            new AgentTelemetryRequest { ForegroundPath = @"C:\Games\other.exe" },
            second);
        time.UtcNow = Now.AddSeconds(2);
        handler.Handle(
            new AgentTelemetryRequest { ForegroundPath = @"C:\Games\second.exe", ScreenLocked = true },
            first);

        var reports = store.GetFreshReports();
        Assert.Equal([1, 2], reports.Select(report => report.SessionId).ToArray());
        Assert.Equal(@"C:\GAMES\SECOND.EXE", reports[0].ForegroundPath);
        Assert.True(reports[0].ScreenLocked);
        Assert.Equal(Now.AddSeconds(2), reports[0].ReceivedAt);
        Assert.Equal(@"C:\GAMES\OTHER.EXE", reports[1].ForegroundPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Handle_rejects_sender_without_positive_session(int? sessionId)
    {
        var (handler, store, _, _) = CreateHandler();
        var identity = FakeClientIdentityProvider.Child with { SessionId = sessionId };

        var response = handler.Handle(
            new AgentTelemetryRequest { ForegroundPath = @"C:\Games\game.exe" },
            identity);

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.AccessDenied, response.ErrorCode);
        Assert.Null(response.Status);
        Assert.Empty(store.GetFreshReports());
    }

    [Fact]
    public void Handle_rejects_invalid_path_and_hash_without_storing_report()
    {
        var (handler, store, _, _) = CreateHandler();

        Assert.Throws<ArgumentException>(() => handler.Handle(
            new AgentTelemetryRequest { ForegroundPath = "relative.exe" },
            FakeClientIdentityProvider.Child));
        Assert.Throws<FormatException>(() => handler.Handle(
            new AgentTelemetryRequest
            {
                ForegroundPath = @"C:\Games\game.exe",
                ForegroundSha256 = "not-a-hash",
            },
            FakeClientIdentityProvider.Child));

        Assert.Empty(store.GetFreshReports());
    }

    [Fact]
    public void Handle_rejects_wrong_request_type_and_null_arguments()
    {
        var (handler, _, _, _) = CreateHandler();

        Assert.Throws<ArgumentNullException>(() =>
            handler.Handle(null!, FakeClientIdentityProvider.Child));
        Assert.Throws<ArgumentNullException>(() => handler.Handle(
            new AgentTelemetryRequest(),
            null!));
        Assert.Throws<ArgumentException>(() => handler.Handle(
            new StatusRequest(),
            FakeClientIdentityProvider.Child));
    }

    [Fact]
    public void Constructor_validates_dependencies()
    {
        var (_, store, _, settings) = CreateHandler();

        Assert.Throws<ArgumentNullException>(() => new AgentTelemetryCommandHandler(null!, settings));
        Assert.Throws<ArgumentNullException>(() => new AgentTelemetryCommandHandler(store, null!));
    }
}
