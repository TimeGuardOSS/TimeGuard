using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Enforcement;

namespace TimeGuard.Service.Tests.Enforcement;

public sealed class WindowsProcessTerminatorTests
{
    private static readonly RunningProcess Game = new(
        100,
        1,
        1,
        @"C:\Games\game.exe",
        new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero),
        null,
        @"TESTPC\Child");

    [Fact]
    public void Returns_api_result_and_validates_arguments()
    {
        var api = new FakeWindowsProcessTerminationApi
        {
            Handler = _ => new ProcessTerminationResult(ProcessTerminationOutcome.Terminated),
        };
        var terminator = new WindowsProcessTerminator(api, new RecordingLogger<WindowsProcessTerminator>());

        var result = terminator.Terminate(Game);

        Assert.Equal(ProcessTerminationOutcome.Terminated, result.Outcome);
        Assert.Equal([Game], api.Requests);
        Assert.Throws<ArgumentNullException>(() => terminator.Terminate(null!));
    }

    [Fact]
    public void Access_denied_is_logged_as_warning_and_returned()
    {
        var api = new FakeWindowsProcessTerminationApi
        {
            Handler = _ => new ProcessTerminationResult(ProcessTerminationOutcome.AccessDenied, 5),
        };
        var logger = new RecordingLogger<WindowsProcessTerminator>();
        var terminator = new WindowsProcessTerminator(api, logger);

        var result = terminator.Terminate(Game);

        Assert.Equal(ProcessTerminationOutcome.AccessDenied, result.Outcome);
        Assert.Equal(5, result.ErrorCode);
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("Отказано в доступе", warning.Message);
        Assert.Contains("100", warning.Message);
        Assert.Contains("5", warning.Message);
    }

    [Fact]
    public void Failed_and_exception_are_logged_not_thrown()
    {
        var api = new FakeWindowsProcessTerminationApi
        {
            Handler = _ => new ProcessTerminationResult(ProcessTerminationOutcome.Failed, 87),
        };
        var logger = new RecordingLogger<WindowsProcessTerminator>();
        var terminator = new WindowsProcessTerminator(api, logger);

        var failed = terminator.Terminate(Game);
        Assert.Equal(ProcessTerminationOutcome.Failed, failed.Outcome);
        Assert.Contains(logger.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("87"));

        api.Handler = _ => throw new InvalidOperationException("boom");
        var thrown = terminator.Terminate(Game);
        Assert.Equal(ProcessTerminationOutcome.Failed, thrown.Outcome);
        Assert.Contains(logger.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Exception is InvalidOperationException);
    }

    [Fact]
    public void Identity_mismatch_and_already_exited_are_logged_at_debug()
    {
        var api = new FakeWindowsProcessTerminationApi
        {
            Handler = _ => new ProcessTerminationResult(ProcessTerminationOutcome.IdentityMismatch),
        };
        var logger = new RecordingLogger<WindowsProcessTerminator>();
        var terminator = new WindowsProcessTerminator(api, logger);

        Assert.Equal(ProcessTerminationOutcome.IdentityMismatch, terminator.Terminate(Game).Outcome);

        api.Handler = _ => new ProcessTerminationResult(ProcessTerminationOutcome.AlreadyExited);
        Assert.Equal(ProcessTerminationOutcome.AlreadyExited, terminator.Terminate(Game).Outcome);

        Assert.Equal(2, logger.Entries.Count(entry => entry.Level == LogLevel.Debug));
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public void Windows_api_rejects_non_positive_process_id_without_native_call()
    {
        var api = new WindowsProcessTerminationApi();
        var invalid = new RunningProcess(0, 0, 1, @"C:\Games\game.exe");

        var result = api.Terminate(invalid);

        Assert.Equal(ProcessTerminationOutcome.Failed, result.Outcome);
        Assert.Equal(87, result.ErrorCode);
        Assert.Throws<ArgumentNullException>(() => api.Terminate(null!));
    }

    [Fact]
    public void Internal_constructor_rejects_null_api()
    {
        Assert.Throws<ArgumentNullException>(
            () => new WindowsProcessTerminator((IWindowsProcessTerminationApi)null!));
    }
}
