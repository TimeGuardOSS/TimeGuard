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

    void WaitForExit(int processId, TimeSpan timeout);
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

    public void WaitForExit(int processId, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            process.WaitForExit((int)Math.Clamp(timeout.TotalMilliseconds, 0, int.MaxValue));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard Setup: не удалось дождаться завершения процесса {processId}: {ex.Message}");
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
    private readonly TimeSpan _waitTimeout;

    public AgentProcessStopper(IAgentProcessApi api, TimeSpan? waitTimeout = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _waitTimeout = waitTimeout ?? TimeSpan.FromSeconds(10);
    }

    public Task StopAsync(string installDirectory, ISetupLog log, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        ArgumentNullException.ThrowIfNull(log);
        cancellationToken.ThrowIfCancellationRequested();

        var expectedPath = Path.GetFullPath(Path.Combine(installDirectory, SetupConstants.AppExeFileName));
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
            _api.Kill(process.Id);
            _api.WaitForExit(process.Id, _waitTimeout);
        }

        return Task.CompletedTask;
    }
}
