using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Windows-реализация мягкого закрытия: перечисляет верхнеуровневые окна текущего
/// рабочего стола, отбирает окна целевого PID и отправляет им WM_CLOSE через
/// PostMessage без ожидания. Если окон не найдено, а процесс работает в другой сессии
/// (служба — в сессии 0), запускает одноразовый помощник в сессии пользователя:
/// только он видит интерактивные окна и может доставить WM_CLOSE. Ошибки отдельных
/// окон и запуска помощника логируются как Warning и не прерывают остальные окна.
/// Требует проверки на VM.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsWindowCloser : IWindowCloser
{
    private readonly IWindowsWindowApi _api;
    private readonly ILogger<WindowsWindowCloser>? _logger;

    public WindowsWindowCloser(ILogger<WindowsWindowCloser>? logger = null)
        : this(new WindowsWindowApi(), logger)
    {
    }

    internal WindowsWindowCloser(IWindowsWindowApi api, ILogger<WindowsWindowCloser>? logger = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _logger = logger;
    }

    public WindowCloseResult CloseWindows(int processId)
    {
        if (processId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processId), processId, "Идентификатор процесса должен быть положительным.");
        }

        IReadOnlyList<IntPtr> windows;
        try
        {
            windows = _api.EnumerateTopLevelWindows() ?? [];
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                ex,
                "Не удалось перечислить окна для мягкого закрытия процесса PID {ProcessId}.",
                processId);
            return new WindowCloseResult(0, 0, 1);
        }

        var matched = 0;
        var posted = 0;
        var failed = 0;
        foreach (var window in windows)
        {
            if (window == IntPtr.Zero)
            {
                continue;
            }

            int windowProcessId;
            try
            {
                windowProcessId = _api.GetWindowProcessId(window);
            }
            catch (Exception ex)
            {
                failed++;
                _logger?.LogWarning(
                    ex,
                    "Не удалось определить PID окна 0x{Window:X} процесса PID {ProcessId}.",
                    window.ToInt64(),
                    processId);
                continue;
            }

            if (windowProcessId != processId)
            {
                continue;
            }

            matched++;
            if (_api.TryPostCloseMessage(window, out var errorCode))
            {
                posted++;
                continue;
            }

            failed++;
            _logger?.LogWarning(
                "Не удалось отправить WM_CLOSE окну 0x{Window:X} процесса PID {ProcessId}: ошибка Win32 {ErrorCode}.",
                window.ToInt64(),
                processId,
                errorCode);
        }

        if (matched > 0 || failed > 0)
        {
            return new WindowCloseResult(matched, posted, failed);
        }

        return TryDelegateToSessionHelper(processId);
    }

    private WindowCloseResult TryDelegateToSessionHelper(int processId)
    {
        var targetSession = _api.GetProcessSessionId(processId);
        var currentSession = _api.GetCurrentSessionId();
        if (targetSession is null
            || currentSession is null
            || targetSession.Value == currentSession.Value)
        {
            return WindowCloseResult.Empty;
        }

        if (_api.TryLaunchCloseHelper(targetSession.Value, processId, out var errorCode))
        {
            _logger?.LogInformation(
                "Мягкое закрытие процесса PID {ProcessId} поручено помощнику в сессии {SessionId}: " +
                "окна интерактивной сессии недоступны из сессии службы.",
                processId,
                targetSession.Value);
            return new WindowCloseResult(0, 0, 0, HelperStarted: true);
        }

        _logger?.LogWarning(
            "Не удалось запустить помощника мягкого закрытия для процесса PID {ProcessId} " +
            "в сессии {SessionId}: ошибка Win32 {ErrorCode}.",
            processId,
            targetSession.Value,
            errorCode);
        return new WindowCloseResult(0, 0, 1);
    }
}
