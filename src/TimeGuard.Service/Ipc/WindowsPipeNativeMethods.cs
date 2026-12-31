using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Вызовы Windows API для определения сессии клиента именованного канала.
/// Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsPipeNativeMethods
{
    private const uint InvalidProcessId = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);

    /// <summary>
    /// Возвращает идентификатор сессии Windows для процесса на другом конце канала.
    /// При невозможности определить возвращает null (авторизация при этом опирается на SID).
    /// </summary>
    public static int? TryGetClientSessionId(NamedPipeServerStream pipe)
    {
        try
        {
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var processId)
                || processId == InvalidProcessId)
            {
                return null;
            }

            using var process = Process.GetProcessById(checked((int)processId));
            return process.SessionId;
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or InvalidOperationException
                                       or Win32Exception
                                       or NotSupportedException
                                       or OverflowException)
        {
            return null;
        }
    }
}
