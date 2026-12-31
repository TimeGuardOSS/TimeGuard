using TimeGuard.Setup.Core.ViewModels;

namespace TimeGuard.Setup.Tests;

public sealed class AsyncRelayCommandTests
{
    [Fact]
    public async Task ExecuteAsync_reports_error_and_releases_execution_state()
    {
        Exception? reported = null;
        var command = new AsyncRelayCommand(
            () => Task.FromException(new InvalidOperationException("boom")),
            onError: ex => reported = ex);

        await command.ExecuteAsync(null);

        Assert.False(command.IsExecuting);
        Assert.True(command.CanExecute(null));
        Assert.IsType<InvalidOperationException>(reported);
    }

    [Fact]
    public async Task Execute_does_not_leak_exception_from_error_handler()
    {
        var command = new AsyncRelayCommand(
            () => Task.FromException(new InvalidOperationException("boom")),
            onError: _ => throw new InvalidOperationException("handler failed"));

        command.Execute(null);

        for (var attempt = 0; attempt < 50 && command.IsExecuting; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.False(command.IsExecuting);
        Assert.True(command.CanExecute(null));
    }
}
