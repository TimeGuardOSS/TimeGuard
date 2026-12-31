using TimeGuard.Service.Enforcement;

namespace TimeGuard.Service.Tests.Enforcement;

public sealed class WindowCloseHelperTests
{
    [Fact]
    public void Non_helper_arguments_are_not_handled()
    {
        var invoked = false;

        var handled = WindowCloseHelper.TryRun(
            ["--other"],
            _ =>
            {
                invoked = true;
                return WindowCloseResult.Empty;
            },
            out var exitCode);

        Assert.False(handled);
        Assert.Equal(0, exitCode);
        Assert.False(invoked);
    }

    [Fact]
    public void Empty_arguments_are_not_handled()
    {
        var handled = WindowCloseHelper.TryRun([], _ => WindowCloseResult.Empty, out var exitCode);

        Assert.False(handled);
        Assert.Equal(0, exitCode);
    }

    [Theory]
    [InlineData("--close-windows")]
    [InlineData("--close-windows", "abc")]
    [InlineData("--close-windows", "0")]
    [InlineData("--close-windows", "-5")]
    [InlineData("--close-windows", "10", "extra")]
    public void Malformed_helper_arguments_fail_without_calling_closer(params string[] args)
    {
        var invoked = false;

        var handled = WindowCloseHelper.TryRun(
            args,
            _ =>
            {
                invoked = true;
                return WindowCloseResult.Empty;
            },
            out var exitCode);

        Assert.True(handled);
        Assert.Equal(2, exitCode);
        Assert.False(invoked);
    }

    [Fact]
    public void Valid_helper_arguments_call_closer_for_pid_and_return_success()
    {
        var requested = 0;

        var handled = WindowCloseHelper.TryRun(
            ["--close-windows", "1234"],
            pid =>
            {
                requested = pid;
                return new WindowCloseResult(1, 1, 0);
            },
            out var exitCode);

        Assert.True(handled);
        Assert.Equal(0, exitCode);
        Assert.Equal(1234, requested);
    }

    [Fact]
    public void Closer_exception_returns_failure_exit_code()
    {
        var handled = WindowCloseHelper.TryRun(
            ["--close-windows", "1234"],
            _ => throw new InvalidOperationException("failed"),
            out var exitCode);

        Assert.True(handled);
        Assert.Equal(1, exitCode);
    }

    [Fact]
    public void Command_line_quotes_executable_and_includes_argument_and_pid()
    {
        var commandLine = WindowCloseHelper.BuildCommandLine(@"C:\Program Files\TimeGuard\TimeGuardSvc.exe", 4321);

        Assert.Equal(
            "\"C:\\Program Files\\TimeGuard\\TimeGuardSvc.exe\" --close-windows 4321",
            commandLine);
    }

    [Fact]
    public void Command_line_builder_validates_arguments()
    {
        Assert.Throws<ArgumentException>(() => WindowCloseHelper.BuildCommandLine(" ", 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowCloseHelper.BuildCommandLine(@"C:\a.exe", 0));
    }
}
