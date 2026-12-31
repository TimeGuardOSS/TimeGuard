using System.Runtime.Versioning;
using TimeGuard.Service.Enforcement;

namespace TimeGuard.Service.Agents;

/// <summary>
/// Windows-реализация запуска агента в сессии пользователя через общий помощник
/// <see cref="WindowsUserProcessNativeMethods"/>: WTSQueryUserToken, дублирование
/// токена и CreateProcessAsUser на рабочем столе <c>winsta0\default</c>.
/// Требует прав LocalSystem и проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAgentProcessLauncher : IAgentProcessLauncher
{
    private const int ErrorInvalidParameter = 87;

    public bool TryLaunch(int sessionId, string executablePath, out int errorCode)
    {
        if (sessionId <= 0 || string.IsNullOrWhiteSpace(executablePath))
        {
            errorCode = ErrorInvalidParameter;
            return false;
        }

        string commandLine;
        try
        {
            commandLine = BuildCommandLine(executablePath);
        }
        catch (ArgumentException)
        {
            errorCode = ErrorInvalidParameter;
            return false;
        }

        return WindowsUserProcessNativeMethods.TryLaunchProcessInUserSession(
            sessionId,
            commandLine,
            out errorCode);
    }

    /// <summary>Формирует командную строку с путём к агенту в кавычках.</summary>
    public static string BuildCommandLine(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException(
                "Путь к исполняемому файлу агента не может быть пустым.",
                nameof(executablePath));
        }

        var trimmed = executablePath.Trim();
        if (trimmed.IndexOfAny(['"', '\r', '\n']) >= 0)
        {
            throw new ArgumentException(
                "Путь к исполняемому файлу агента содержит недопустимые символы.",
                nameof(executablePath));
        }

        return $"\"{trimmed}\"";
    }
}
