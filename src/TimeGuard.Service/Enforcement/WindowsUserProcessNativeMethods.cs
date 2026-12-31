using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using TimeGuard.Windows;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// P/Invoke для запуска одноразового процесса в интерактивной сессии пользователя:
/// WTSQueryUserToken, дублирование primary-токена, включение привилегий LocalSystem
/// и CreateProcessAsUser на рабочем столе winsta0\default. Не ждёт завершения
/// процесса. Требует проверки на Windows VM (права LocalSystem, SeTcbPrivilege).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsUserProcessNativeMethods
{
    private const uint TokenAllAccess = 0x000F01FF;
    private const uint TokenPrimary = 1;
    private const int SecurityImpersonation = 2;
    private const uint CreateNoWindow = 0x08000000;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const int ErrorNotAllAssigned = 1300;

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public Luid Luid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public uint dwX;
        public uint dwY;
        public uint dwXSize;
        public uint dwYSize;
        public uint dwXCountChars;
        public uint dwYCountChars;
        public uint dwFillAttribute;
        public uint dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(
        IntPtr existingToken,
        uint desiredAccess,
        IntPtr tokenAttributes,
        int impersonationLevel,
        int tokenType,
        out IntPtr newToken);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessAsUserW(
        IntPtr token,
        string? applicationName,
        StringBuilder commandLine,
        IntPtr processAttributes,
        IntPtr threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint creationFlags,
        IntPtr environment,
        string? currentDirectory,
        ref StartupInfo startupInfo,
        out ProcessInformation processInformation);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(
        IntPtr processHandle,
        uint desiredAccess,
        out IntPtr tokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValueW(
        string? systemName,
        string name,
        out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr tokenHandle,
        [MarshalAs(UnmanagedType.Bool)] bool disableAllPrivileges,
        ref TokenPrivileges newState,
        uint bufferLength,
        IntPtr previousState,
        IntPtr returnLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateEnvironmentBlock(
        out IntPtr environment,
        IntPtr token,
        [MarshalAs(UnmanagedType.Bool)] bool inherit);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Запускает процесс в интерактивной сессии пользователя (рабочий стол
    /// winsta0\default) с токеном этой сессии. Требует прав LocalSystem/SeTcbPrivilege.
    /// Не ждёт завершения процесса; при ошибке возвращает код Win32.
    /// </summary>
    public static bool TryLaunchProcessInUserSession(
        int sessionId,
        string commandLine,
        out int errorCode)
    {
        errorCode = 0;
        if (sessionId < 0 || string.IsNullOrWhiteSpace(commandLine))
        {
            errorCode = 87; // ERROR_INVALID_PARAMETER
            return false;
        }

        TryEnablePrivilege("SeTcbPrivilege");
        TryEnablePrivilege("SeAssignPrimaryTokenPrivilege");
        TryEnablePrivilege("SeIncreaseQuotaPrivilege");

        if (!WindowsSessionNativeMethods.TryQueryUserToken(sessionId, out var userToken))
        {
            errorCode = Marshal.GetLastWin32Error();
            return false;
        }

        IntPtr primaryToken = IntPtr.Zero;
        IntPtr environmentBlock = IntPtr.Zero;
        IntPtr processHandle = IntPtr.Zero;
        IntPtr threadHandle = IntPtr.Zero;
        try
        {
            if (!DuplicateTokenEx(
                    userToken,
                    TokenAllAccess,
                    IntPtr.Zero,
                    SecurityImpersonation,
                    (int)TokenPrimary,
                    out primaryToken)
                || primaryToken == IntPtr.Zero)
            {
                errorCode = Marshal.GetLastWin32Error();
                return false;
            }

            // Служба работает под SYSTEM, поэтому без явного блока окружения
            // пользователя дочерний процесс получил бы SYSTEM-профиль (USERPROFILE,
            // TEMP и т. п.) — например, диалог выбора файла открывался бы в
            // недоступной папке systemprofile. Требует проверки на Windows VM.
            if (!CreateEnvironmentBlock(out environmentBlock, primaryToken, false)
                || environmentBlock == IntPtr.Zero)
            {
                errorCode = Marshal.GetLastWin32Error();
                environmentBlock = IntPtr.Zero;
                return false;
            }

            var startupInfo = new StartupInfo
            {
                cb = Marshal.SizeOf<StartupInfo>(),
                lpDesktop = @"winsta0\default",
            };

            var commandLineBuffer = new StringBuilder(commandLine);
            if (!CreateProcessAsUserW(
                    primaryToken,
                    null,
                    commandLineBuffer,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    CreateNoWindow | CreateUnicodeEnvironment,
                    environmentBlock,
                    null,
                    ref startupInfo,
                    out var processInformation))
            {
                errorCode = Marshal.GetLastWin32Error();
                return false;
            }

            processHandle = processInformation.hProcess;
            threadHandle = processInformation.hThread;
            return true;
        }
        finally
        {
            if (processHandle != IntPtr.Zero)
            {
                CloseHandle(processHandle);
            }

            if (threadHandle != IntPtr.Zero)
            {
                CloseHandle(threadHandle);
            }

            if (environmentBlock != IntPtr.Zero)
            {
                DestroyEnvironmentBlock(environmentBlock);
            }

            if (primaryToken != IntPtr.Zero)
            {
                CloseHandle(primaryToken);
            }

            CloseHandle(userToken);
        }
    }

    private static void TryEnablePrivilege(string privilegeName)
    {
        if (!OpenProcessToken(
                GetCurrentProcess(),
                TokenAdjustPrivileges | TokenQuery,
                out var token)
            || token == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (!LookupPrivilegeValueW(null, privilegeName, out var luid))
            {
                return;
            }

            var privileges = new TokenPrivileges
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SePrivilegeEnabled,
            };

            if (AdjustTokenPrivileges(
                    token,
                    false,
                    ref privileges,
                    0,
                    IntPtr.Zero,
                    IntPtr.Zero))
            {
                // При ERROR_NOT_ALL_ASSIGNED право не выдано, но это не мешает
                // последующему вызову API вернуть точную ошибку доступа.
                _ = Marshal.GetLastWin32Error() == ErrorNotAllAssigned;
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }
}
