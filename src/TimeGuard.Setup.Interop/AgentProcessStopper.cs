using System.ComponentModel;
using System.Diagnostics;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Interop;

/// <summary>Снимок процесса TimeGuard.App: идентификатор и полный путь исполняемого файла.</summary>
public sealed record AgentProcessInfo(int Id, string? FilePath);

/// <summary>Системные операции над процессами агента (изолированы для тестов).</summary>
public interface IAgentProcessApi
{
    IReadOnlyList<AgentProcessInfo> FindAgentProcesses();

    void Kill(int processId);

    Task<bool> WaitForExitAsync(
        int processId,
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

/// <summary>Завершение процессов TimeGuard.App из Windows (требует проверки на Windows VM).</summary>
public sealed class WindowsAgentProcessApi : IAgentProcessApi
{
    private const string ProcessName = "TimeGuard.App";

    public IReadOnlyList<AgentProcessInfo> FindAgentProcesses()
    {
        var result = new List<AgentProcessInfo>();
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(ProcessName);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return result;
        }

        foreach (var process in processes)
        {
            try
            {
                string? filePath = null;
                try
                {
                    filePath = process.MainModule?.FileName;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"TimeGuard Setup: не удалось получить путь процесса {process.Id}: {ex.Message}");
                }

                result.Add(new AgentProcessInfo(process.Id, filePath));
            }
            finally
            {
                process.Dispose();
            }
        }

        return result;
    }

    public void Kill(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            process.Kill();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard Setup: не удалось завершить процесс {processId}: {ex.Message}");
        }
    }

    public async Task<bool> WaitForExitAsync(
        int processId,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var process = Process.GetProcessById(processId);
            if (timeout <= TimeSpan.Zero)
            {
                return process.HasExited;
            }

            using var timeoutCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
            timeoutCancellation.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(timeoutCancellation.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }
        catch (ArgumentException)
        {
            // The process has already exited.
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard Setup: не удалось дождаться завершения процесса {processId}: {ex.Message}");
            return false;
        }
    }
}

/// <summary>
/// Завершает только процессы агента, запущенные из каталога установки TimeGuard;
/// процессы с тем же именем из других каталогов не трогаются.
/// </summary>
public sealed class AgentProcessStopper
{
    private const string ProcessName = "TimeGuard.App";
    private readonly IAgentProcessApi _api;
    private readonly IAgentShutdownSignalFactory _shutdownSignals;
    private readonly TimeSpan _waitTimeout;
    private readonly TimeSpan _gracefulTimeout;

    public AgentProcessStopper(IAgentProcessApi api, TimeSpan? waitTimeout = null)
        : this(
            api,
            waitTimeout ?? TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(5),
            new WindowsAgentShutdownSignalFactory())
    {
    }

    internal AgentProcessStopper(
        IAgentProcessApi api,
        TimeSpan waitTimeout,
        TimeSpan gracefulTimeout,
        IAgentShutdownSignalFactory shutdownSignals)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _shutdownSignals = shutdownSignals ?? throw new ArgumentNullException(nameof(shutdownSignals));
        _waitTimeout = waitTimeout;
        _gracefulTimeout = gracefulTimeout;
    }

    public async Task StopAsync(
        string installDirectory,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        ArgumentNullException.ThrowIfNull(log);
        cancellationToken.ThrowIfCancellationRequested();

        var expectedPath = Path.GetFullPath(Path.Combine(installDirectory, SetupConstants.AppExeFileName));
        var targets = new List<AgentProcessInfo>();
        foreach (var process in _api.FindAgentProcesses())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(process.FilePath))
            {
                log.Info($"Процесс {ProcessName} (PID {process.Id}) пропущен: путь недоступен.");
                continue;
            }

            string actualPath;
            try
            {
                actualPath = Path.GetFullPath(process.FilePath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                log.Warn($"Процесс {ProcessName} (PID {process.Id}) пропущен: некорректный путь «{process.FilePath}».");
                continue;
            }

            if (!string.Equals(actualPath, expectedPath, StringComparison.OrdinalIgnoreCase))
            {
                log.Info($"Процесс {ProcessName} (PID {process.Id}) из другого каталога не завершается: «{actualPath}».");
                continue;
            }

            log.Info($"Завершение процесса {ProcessName} (PID {process.Id}) из «{actualPath}».");
            targets.Add(process);
        }

        if (targets.Count == 0)
        {
            return;
        }

        var remaining = new List<AgentProcessInfo>(targets);
        IAgentShutdownSignal? shutdownSignal = null;
        try
        {
            try
            {
                shutdownSignal = _shutdownSignals.TryOpenOrCreate(installDirectory);
                if (shutdownSignal?.TrySignal() == true)
                {
                    var deadline = Stopwatch.StartNew();
                    foreach (var process in targets)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var remainingTime = _gracefulTimeout - deadline.Elapsed;
                        if (remainingTime < TimeSpan.Zero)
                        {
                            remainingTime = TimeSpan.Zero;
                        }

                        if (await _api
                            .WaitForExitAsync(process.Id, remainingTime, cancellationToken)
                            .ConfigureAwait(false))
                        {
                            remaining.Remove(process);
                            log.Info(
                                $"Agent process {ProcessName} (PID {process.Id}) exited after the graceful shutdown request.");
                        }
                    }
                }
                else
                {
                    log.Warn(
                        "Graceful agent shutdown is unavailable; using forced termination if processes remain.");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.Warn($"Graceful agent shutdown failed; falling back to forced termination: {ex.Message}");
            }

            cancellationToken.ThrowIfCancellationRequested();
            foreach (var process in remaining)
            {
                cancellationToken.ThrowIfCancellationRequested();
                log.Warn(
                    $"Agent process {ProcessName} (PID {process.Id}) did not exit gracefully within " +
                    $"{_gracefulTimeout.TotalSeconds:0.#} seconds; forcing termination.");
                _api.Kill(process.Id);
                await _api
                    .WaitForExitAsync(process.Id, _waitTimeout, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            shutdownSignal?.Dispose();
        }
    }
}
