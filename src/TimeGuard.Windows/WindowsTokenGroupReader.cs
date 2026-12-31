using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TimeGuard.Windows;

/// <summary>
/// Чтение нативных групп токена Windows через GetTokenInformation(TokenGroups)
/// и типа повышения прав (TokenElevationType). Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsTokenGroupReader
{
    private const int TokenGroupsClass = 2;
    private const int TokenElevationTypeClass = 18;
    private const int TokenElevationTypeLimited = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public IntPtr Sid;
        public uint Attributes;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        IntPtr tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertSidToStringSidW(IntPtr sid, out IntPtr stringSid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    /// <summary>
    /// Возвращает все группы токена (включая deny-only) с их атрибутами.
    /// При ошибке возвращает false и пустой список.
    /// </summary>
    public static bool TryGetGroups(
        IntPtr tokenHandle,
        out IReadOnlyList<WindowsTokenGroup> groups)
    {
        groups = [];
        if (tokenHandle == IntPtr.Zero)
        {
            return false;
        }

        // Первый вызов с нулевым буфером ожидаемо возвращает false и
        // ERROR_INSUFFICIENT_BUFFER, заполняя required.
        GetTokenInformation(tokenHandle, TokenGroupsClass, IntPtr.Zero, 0, out var required);
        if (required <= 0)
        {
            return false;
        }

        var buffer = Marshal.AllocHGlobal(required);
        try
        {
            if (!GetTokenInformation(
                    tokenHandle,
                    TokenGroupsClass,
                    buffer,
                    required,
                    out var written)
                || written < IntPtr.Size)
            {
                return false;
            }

            // TOKEN_GROUPS: DWORD GroupCount + выравнивание до указателя,
            // затем SID_AND_ATTRIBUTES[GroupCount].
            var count = Marshal.ReadInt32(buffer, 0);
            var headerSize = IntPtr.Size;
            var entrySize = Marshal.SizeOf<SidAndAttributes>();
            if (count < 0
                || entrySize <= 0
                || count > (written - headerSize) / entrySize)
            {
                return false;
            }

            var result = new List<WindowsTokenGroup>(count);
            for (var index = 0; index < count; index++)
            {
                var entry = Marshal.PtrToStructure<SidAndAttributes>(
                    IntPtr.Add(buffer, headerSize + index * entrySize));
                if (entry.Sid == IntPtr.Zero || !TryConvertSid(entry.Sid, out var sid))
                {
                    continue;
                }

                result.Add(new WindowsTokenGroup(sid, entry.Attributes));
            }

            groups = result;
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Возвращает true, если токен является ограниченным (Limited) токеном UAC.
    /// </summary>
    public static bool IsLimitedElevation(IntPtr tokenHandle)
    {
        if (tokenHandle == IntPtr.Zero)
        {
            return false;
        }

        var buffer = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            return GetTokenInformation(
                       tokenHandle,
                       TokenElevationTypeClass,
                       buffer,
                       sizeof(int),
                       out _)
                   && Marshal.ReadInt32(buffer) == TokenElevationTypeLimited;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static bool TryConvertSid(IntPtr sid, out string value)
    {
        value = string.Empty;
        if (!ConvertSidToStringSidW(sid, out var stringSid) || stringSid == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            value = Marshal.PtrToStringUni(stringSid) ?? string.Empty;
            return value.Length > 0;
        }
        finally
        {
            LocalFree(stringSid);
        }
    }
}
