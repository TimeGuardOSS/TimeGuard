using System.Runtime.Versioning;
using TimeGuard.Core;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Windows-реализация завершения процесса: открывает процесс, проверяет, что он ещё
/// выполняется, сверяет сессию/время запуска/путь с ожидаемым снимком и вызывает
/// TerminateProcess. Не ждёт завершения. Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsProcessTerminationApi : IWindowsProcessTerminationApi
{
    public ProcessTerminationResult Terminate(RunningProcess expectedProcess)
    {
        ArgumentNullException.ThrowIfNull(expectedProcess);

        if (expectedProcess.ProcessId <= 0)
        {
            return new ProcessTerminationResult(ProcessTerminationOutcome.Failed, 87);
        }

        var handle = WindowsProcessTerminationNativeMethods.OpenForTermination(
            expectedProcess.ProcessId,
            out var openError);
        if (handle == IntPtr.Zero)
        {
            if (openError == WindowsProcessTerminationNativeMethods.ErrorInvalidParameter)
            {
                return new ProcessTerminationResult(ProcessTerminationOutcome.AlreadyExited, openError);
            }

            if (openError == WindowsProcessTerminationNativeMethods.ErrorAccessDenied)
            {
                return new ProcessTerminationResult(ProcessTerminationOutcome.AccessDenied, openError);
            }

            return new ProcessTerminationResult(ProcessTerminationOutcome.Failed, openError);
        }

        try
        {
            if (WindowsProcessTerminationNativeMethods.TryIsStillActive(handle, out var isActive) && !isActive)
            {
                return new ProcessTerminationResult(ProcessTerminationOutcome.AlreadyExited);
            }

            var actualSessionId = WindowsProcessTerminationNativeMethods.GetSessionId(expectedProcess.ProcessId);
            var actualStartTime = WindowsProcessTerminationNativeMethods.TryGetStartTime(handle);
            var actualPath = WindowsProcessTerminationNativeMethods.TryGetExecutablePath(handle);
            if (!ProcessIdentityGuard.Matches(expectedProcess, actualSessionId, actualStartTime, actualPath))
            {
                return new ProcessTerminationResult(ProcessTerminationOutcome.IdentityMismatch);
            }

            if (WindowsProcessTerminationNativeMethods.TryTerminate(handle, out var terminateError))
            {
                return new ProcessTerminationResult(ProcessTerminationOutcome.Terminated);
            }

            if (terminateError == WindowsProcessTerminationNativeMethods.ErrorAccessDenied)
            {
                return new ProcessTerminationResult(ProcessTerminationOutcome.AccessDenied, terminateError);
            }

            if (terminateError == WindowsProcessTerminationNativeMethods.ErrorInvalidParameter)
            {
                return new ProcessTerminationResult(ProcessTerminationOutcome.AlreadyExited, terminateError);
            }

            return new ProcessTerminationResult(ProcessTerminationOutcome.Failed, terminateError);
        }
        finally
        {
            WindowsProcessTerminationNativeMethods.Close(handle);
        }
    }
}
