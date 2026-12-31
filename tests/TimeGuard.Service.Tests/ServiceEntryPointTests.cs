using Microsoft.Extensions.Hosting;
using TimeGuard.Service.Hosting;
using TimeGuard.Service.Paths;

namespace TimeGuard.Service.Tests;

public sealed class ServiceEntryPointTests
{
    private sealed class FailingHostLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) =>
            Task.FromException(new InvalidOperationException("Сбой запуска хоста."));

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Fact]
    public void Run_RejectsNullArgs()
    {
        Assert.Throws<ArgumentNullException>(() => ServiceEntryPoint.Run(null!));
    }

    [Fact]
    public void Run_WhenHostStartFails_ReturnsFailureCodeAndWritesLogs()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        var exitCode = ServiceEntryPoint.Run(
            Array.Empty<string>(),
            paths,
            new FailingHostLifetime());

        Assert.Equal(1, exitCode);
        var logFile = Assert.Single(Directory.GetFiles(paths.LogsDirectory, "timeguard-*.log"));
        var content = File.ReadAllText(logFile);
        Assert.Contains("аварийно завершилась", content);
        Assert.Contains("Сбой запуска хоста", content);
    }
}
