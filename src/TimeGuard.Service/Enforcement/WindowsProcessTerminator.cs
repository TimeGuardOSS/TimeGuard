using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using TimeGuard.Core;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Windows-реализация принудительного завершения процесса. Отказ доступа и прочие
/// ошибки логируются как Warning и возвращаются в результате, не выбрасываясь наружу.
/// Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProcessTerminator : IProcessTerminator
{
    private readonly IWindowsProcessTerminationApi _api;
    private readonly ILogger<WindowsProcessTerminator>? _logger;

    public WindowsProcessTerminator(ILogger<WindowsProcessTerminator>? logger = null)
        : this(new WindowsProcessTerminationApi(), logger)
    {
    }

    internal WindowsProcessTerminator(
        IWindowsProcessTerminationApi api,
        ILogger<WindowsProcessTerminator>? logger = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _logger = logger;
    }

    public ProcessTerminationResult Terminate(RunningProcess expectedProcess)
    {
        ArgumentNullException.ThrowIfNull(expectedProcess);

        ProcessTerminationResult result;
        try
        {
            result = _api.Terminate(expectedProcess);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                ex,
                "Ошибка при завершении процесса {Path} (PID {ProcessId}).",
                expectedProcess.ExecutablePath,
                expectedProcess.ProcessId);
            return new ProcessTerminationResult(ProcessTerminationOutcome.Failed);
        }

        switch (result.Outcome)
        {
            case ProcessTerminationOutcome.AccessDenied:
                _logger?.LogWarning(
                    "Отказано в доступе при завершении процесса {Path} (PID {ProcessId}): ошибка Win32 {ErrorCode}.",
                    expectedProcess.ExecutablePath,
                    expectedProcess.ProcessId,
                    result.ErrorCode);
                break;
            case ProcessTerminationOutcome.Failed:
                _logger?.LogWarning(
                    "Не удалось завершить процесс {Path} (PID {ProcessId}): ошибка Win32 {ErrorCode}.",
                    expectedProcess.ExecutablePath,
                    expectedProcess.ProcessId,
                    result.ErrorCode);
                break;
            case ProcessTerminationOutcome.IdentityMismatch:
                _logger?.LogDebug(
                    "Процесс PID {ProcessId} ({Path}) пропущен: PID уже принадлежит другому процессу.",
                    expectedProcess.ProcessId,
                    expectedProcess.ExecutablePath);
                break;
            case ProcessTerminationOutcome.AlreadyExited:
                _logger?.LogDebug(
                    "Процесс PID {ProcessId} ({Path}) уже завершился до принудительного завершения.",
                    expectedProcess.ProcessId,
                    expectedProcess.ExecutablePath);
                break;
            case ProcessTerminationOutcome.Terminated:
                _logger?.LogDebug(
                    "Процесс PID {ProcessId} ({Path}) завершён принудительно.",
                    expectedProcess.ProcessId,
                    expectedProcess.ExecutablePath);
                break;
            default:
                _logger?.LogWarning(
                    "Неизвестный результат завершения процесса PID {ProcessId}: {Outcome}.",
                    expectedProcess.ProcessId,
                    result.Outcome);
                break;
        }

        return result;
    }
}
