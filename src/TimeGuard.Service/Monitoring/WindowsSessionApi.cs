using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using TimeGuard.Service.Logging;
using TimeGuard.Windows;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Windows-реализация доступа к сессиям Windows через WTS API: перечисление сессий,
/// получение токена пользователя, его имени, SID и признака администратора.
/// Требует проверки на Windows VM (в том числе работа из-под LocalSystem).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsSessionApi : IWindowsSessionApi
{
    private readonly ILogger<WindowsSessionApi>? _logger;
    private readonly LogThrottle _logThrottle;

    public WindowsSessionApi(
        ILogger<WindowsSessionApi>? logger = null,
        TimeProvider? timeProvider = null,
        TimeSpan? warningInterval = null)
    {
        _logger = logger;
        _logThrottle = new LogThrottle(warningInterval, timeProvider);
    }

    public IReadOnlyList<RawWindowsSession> EnumerateSessions() =>
        WindowsSessionNativeMethods.EnumerateSessions()
            .Select(session => new RawWindowsSession(
                session.SessionId,
                session.WinStationName,
                session.State))
            .ToList();

    public WindowsSessionAccount? TryGetAccount(int sessionId)
    {
        if (!WindowsSessionNativeMethods.TryQueryUserToken(sessionId, out var token))
        {
            if (_logger is not null && _logThrottle.ShouldLog($"token:{sessionId}"))
            {
                _logger.LogWarning(
                    "Не удалось получить токен пользователя сессии {SessionId}: {Error}.",
                    sessionId,
                    new Win32Exception().Message);
            }

            return null;
        }

        try
        {
            using var identity = new WindowsIdentity(token);
            var userName = identity.Name;
            if (string.IsNullOrWhiteSpace(userName))
            {
                return null;
            }

            return new WindowsSessionAccount(
                userName,
                identity.User?.Value,
                WindowsTokenInspector.IsAdministrator(identity));
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or InvalidOperationException
                                       or SecurityException
                                       or UnauthorizedAccessException
                                       or Win32Exception
                                       or PlatformNotSupportedException)
        {
            if (_logger is not null && _logThrottle.ShouldLog($"account:{sessionId}"))
            {
                _logger.LogWarning(
                    ex,
                    "Не удалось определить учётную запись сессии {SessionId}.",
                    sessionId);
            }

            return null;
        }
        finally
        {
            WindowsSessionNativeMethods.CloseTokenHandle(token);
        }
    }
}
