using TimeGuard.App.Core.Commands;

namespace TimeGuard.App.Tests;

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
        Assert.Equal("boom", reported!.Message);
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

    [Fact]
    public async Task ExecuteAsync_is_not_reentrant_while_running()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var command = new AsyncRelayCommand(async () =>
        {
            Interlocked.Increment(ref calls);
            await gate.Task;
        });

        var first = command.ExecuteAsync(null);
        Assert.False(command.CanExecute(null));
        await command.ExecuteAsync(null);
        Assert.Equal(1, Volatile.Read(ref calls));

        gate.SetResult();
        await first;
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task Cancellation_releases_execution_state()
    {
        var command = new AsyncRelayCommand(
            () => Task.FromCanceled(new CancellationToken(canceled: true)));

        await command.ExecuteAsync(null);

        Assert.False(command.IsExecuting);
        Assert.True(command.CanExecute(null));
    }
}
