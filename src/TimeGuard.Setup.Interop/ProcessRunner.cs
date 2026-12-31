using System.Diagnostics;
using System.Text;
using TimeGuard.Setup.Core.Installation;

namespace TimeGuard.Setup.Interop;

/// <summary>Результат запуска внешней программы (sc.exe, icacls.exe, powershell.exe).</summary>
public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>Запуск консольных утилит Windows без оболочки.</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    /// <summary>Синхронный запуск для небольших проверок (например, sc query в пробе установки).</summary>
    ProcessResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout);
}

/// <summary>Запуск скрытого процесса (отложенный скрипт удаления).</summary>
public interface IHiddenProcessLauncher
{
    void StartHidden(string fileName, IReadOnlyList<string> arguments);
}

/// <summary>
/// Реализация через <see cref="Process"/>: перенаправляет stdout/stderr, ограничивает время
/// выполнения и не показывает окно. Требует проверки на Windows VM.
/// </summary>
public sealed class ProcessRunner : IProcessRunner, IHiddenProcessLauncher
{
    private const int DefaultTimeoutSeconds = 60;

    public async Task<ProcessResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        if (timeout <= TimeSpan.Zero)
        {
            timeout = TimeSpan.FromSeconds(DefaultTimeoutSeconds);
        }

        var startInfo = CreateStartInfo(fileName, arguments);
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.RedirectStandardInput = false;

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new SetupOperationException($"Не удалось запустить «{fileName}».");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new SetupOperationException($"Не удалось запустить «{fileName}»: {ex.Message}", ex);
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new SetupOperationException(
                $"Программа «{Path.GetFileName(fileName)}» не завершилась за {timeout.TotalSeconds:0} с.");
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return new ProcessResult(process.ExitCode, stdout, stderr);
    }

    public ProcessResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        if (timeout <= TimeSpan.Zero)
        {
            timeout = TimeSpan.FromSeconds(DefaultTimeoutSeconds);
        }

        var startInfo = CreateStartInfo(fileName, arguments);
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.RedirectStandardInput = false;

        using var process = new Process { StartInfo = startInfo };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        using var stdoutClosed = new ManualResetEventSlim(false);
        using var stderrClosed = new ManualResetEventSlim(false);
        process.OutputDataReceived += (_, args) =>
        {
            if (args.Data is null)
            {
                stdoutClosed.Set();
            }
            else
            {
                stdout.AppendLine(args.Data);
            }
        };
        process.ErrorDataReceived += (_, args) =>
        {
            if (args.Data is null)
            {
                stderrClosed.Set();
            }
            else
            {
                stderr.AppendLine(args.Data);
            }
        };

        try
        {
            if (!process.Start())
            {
                throw new SetupOperationException($"Не удалось запустить «{fileName}».");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new SetupOperationException($"Не удалось запустить «{fileName}»: {ex.Message}", ex);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var timeoutMs = (int)Math.Clamp(timeout.TotalMilliseconds, 1, int.MaxValue);
        if (!process.WaitForExit(timeoutMs))
        {
            TryKill(process);
            throw new SetupOperationException(
                $"Программа «{Path.GetFileName(fileName)}» не завершилась за {timeout.TotalSeconds:0} с.");
        }

        // Ждём закрытия потоков вывода после завершения процесса, но не бесконечно.
        stdoutClosed.Wait(TimeSpan.FromSeconds(5));
        stderrClosed.Wait(TimeSpan.FromSeconds(5));
        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    public void StartHidden(string fileName, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);

        var startInfo = CreateStartInfo(fileName, arguments);
        startInfo.RedirectStandardOutput = false;
        startInfo.RedirectStandardError = false;
        startInfo.CreateNoWindow = true;
        startInfo.WindowStyle = ProcessWindowStyle.Hidden;

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                throw new SetupOperationException($"Не удалось запустить «{fileName}».");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new SetupOperationException($"Не удалось запустить «{fileName}»: {ex.Message}", ex);
        }
    }

    private static ProcessStartInfo CreateStartInfo(string fileName, IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard Setup: не удалось завершить процесс {process.Id}: {ex.Message}");
        }
    }
}
