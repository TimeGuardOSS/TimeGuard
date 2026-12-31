using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// P/Invoke для сведений о процессе Windows по дескриптору: путь к .exe через
/// QueryFullProcessImageName, время запуска через GetProcessTimes и владелец через
/// OpenProcessToken/WindowsIdentity. Требует проверки на Windows VM (права SYSTEM,
/// защищённые процессы, 64-битные пути).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsProcessDetailsNativeMethods
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int InitialPathBufferSize = 1024;
    private const int MaxPathBufferSize = 32_768;
    private const int ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr process,
        uint flags,
        StringBuilder exeName,
        ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(
        IntPtr process,
        out FileTime creationTime,
        out FileTime exitTime,
        out FileTime kernelTime,
        out FileTime userTime);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(
        IntPtr processHandle,
        uint desiredAccess,
        out IntPtr tokenHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Путь к исполняемому файлу процесса или null, если он недоступен.</summary>
    public static string? TryGetProcessPath(int processId)
    {
        if (processId <= 0)
        {
            return null;
        }

        var handle = OpenProcess(ProcessQueryLimitedInformation, false, unchecked((uint)processId));
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return TryGetExecutablePath(handle);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// Получает путь к .exe и время запуска процесса без запроса владельца.
    /// Недоступные сведения возвращаются как null; исключения наружу не выбрасываются.
    /// Требует проверки на Windows VM.
    /// </summary>
    public static WindowsProcessDetails ResolveProcessPathAndStartTime(int processId)
    {
        if (processId <= 0)
        {
            return new WindowsProcessDetails(null, null, null);
        }

        var handle = OpenProcess(ProcessQueryLimitedInformation, false, unchecked((uint)processId));
        if (handle == IntPtr.Zero)
        {
            return new WindowsProcessDetails(null, null, null);
        }

        try
        {
            return new WindowsProcessDetails(
                TryGetExecutablePath(handle),
                TryGetStartTime(handle),
                Owner: null);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// Получает путь к .exe, время запуска и владельца процесса по его дескриптору.
    /// Недоступные сведения возвращаются как null; исключения наружу не выбрасываются.
    /// </summary>
    public static WindowsProcessDetails ResolveProcessDetails(int processId)
    {
        if (processId <= 0)
        {
            return new WindowsProcessDetails(null, null, null);
        }

        var handle = OpenProcess(ProcessQueryLimitedInformation, false, unchecked((uint)processId));
        if (handle == IntPtr.Zero)
        {
            return new WindowsProcessDetails(null, null, null);
        }

        try
        {
            return new WindowsProcessDetails(
                TryGetExecutablePath(handle),
                TryGetStartTime(handle),
                TryGetOwner(handle));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// Быстро получает время запуска процесса для проверки, что PID всё ещё
    /// принадлежит тому же экземпляру. Недоступное время возвращается как null.
    /// </summary>
    public static DateTimeOffset? TryGetStartTime(int processId)
    {
        if (processId <= 0)
        {
            return null;
        }

        var handle = OpenProcess(ProcessQueryLimitedInformation, false, unchecked((uint)processId));
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return TryGetStartTime(handle);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string? TryGetExecutablePath(IntPtr processHandle)
    {
        var capacity = InitialPathBufferSize;
        while (true)
        {
            var buffer = new StringBuilder(capacity);
            var size = (uint)capacity;
            if (QueryFullProcessImageNameW(processHandle, 0, buffer, ref size))
            {
                return size == 0 ? null : buffer.ToString(0, checked((int)size));
            }

            if (Marshal.GetLastWin32Error() != ErrorInsufficientBuffer
                || capacity >= MaxPathBufferSize)
            {
                return null;
            }

            // Буфер был мал: увеличиваем его до требуемого размера или вдвое.
            var required = size > (uint)capacity
                ? (int)Math.Min(size, (uint)MaxPathBufferSize)
                : capacity * 2;
            capacity = Math.Min(Math.Max(required, capacity * 2), MaxPathBufferSize);
        }
    }

    private static DateTimeOffset? TryGetStartTime(IntPtr processHandle)
    {
        if (!GetProcessTimes(processHandle, out var creation, out _, out _, out _))
        {
            return null;
        }

        var fileTime = ((long)creation.HighDateTime << 32) | creation.LowDateTime;
        if (fileTime <= 0)
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromFileTime(fileTime);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string? TryGetOwner(IntPtr processHandle)
    {
        if (!OpenProcessToken(processHandle, TokenQuery, out var token) || token == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            using var identity = new WindowsIdentity(token);
            var sid = identity.User;
            if (sid is null)
            {
                return null;
            }

            try
            {
                return sid.Translate(typeof(NTAccount)).Value;
            }
            catch (Exception ex) when (ex is IdentityNotMappedException
                                           or SystemException
                                           or InvalidOperationException)
            {
                return sid.Value;
            }
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or InvalidOperationException
                                       or SecurityException
                                       or UnauthorizedAccessException
                                       or Win32Exception
                                       or PlatformNotSupportedException)
        {
            return null;
        }
        finally
        {
            CloseHandle(token);
        }
    }
}
