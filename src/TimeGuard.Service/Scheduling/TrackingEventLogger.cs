using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Scheduling;

/// <summary>
/// Пишет в лог только изменения состояния слежения и значимые события тика:
/// найденные/завершённые сессии ребёнка, переход между телеметрией агента и резервным
/// учётом, паузу и возобновление из-за блокировки экрана, исчерпание лимита и его снятие.
/// Повторные тики в том же состоянии записей не добавляют.
/// </summary>
internal sealed class TrackingEventLogger
{
    private readonly ILogger _logger;
    private readonly AgentTelemetryOptions _agentTelemetryOptions;
    private readonly object _sync = new();
    private Dictionary<int, UserSessionInfo> _sessions = new();
    private bool _sessionsInitialized;
    private bool? _telemetryAvailable;
    private bool? _limitExhausted;
    private bool? _screenLockPaused;

    public TrackingEventLogger(ILogger logger, AgentTelemetryOptions agentTelemetryOptions)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _agentTelemetryOptions = agentTelemetryOptions
                                 ?? throw new ArgumentNullException(nameof(agentTelemetryOptions));
        _agentTelemetryOptions.Validate();
    }

    /// <summary>Сопоставляет текущее состояние тика с предыдущим и логирует переходы.</summary>
    public void Observe(
        MonitoringSnapshot snapshot,
        UsageTickPlan plan,
        TimeGuardStatus status,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(status);

        lock (_sync)
        {
            var monitoredSessionIds = ObserveSessions(snapshot.Sessions);
            var telemetryAvailable = ObserveTelemetry(
                snapshot.AgentReports,
                monitoredSessionIds,
                nowUtc);
            ObserveScreenLock(plan, telemetryAvailable);
            ObserveLimit(status);
        }
    }

    private IReadOnlySet<int> ObserveSessions(IReadOnlyList<UserSessionInfo> sessions)
    {
        var current = new Dictionary<int, UserSessionInfo>();
        foreach (var session in sessions)
        {
            if (MonitoredSessionPolicy.IsMonitored(session))
            {
                current[session.SessionId] = session;
            }
        }

        var added = new List<UserSessionInfo>();
        var removed = new List<UserSessionInfo>();
        foreach (var (sessionId, session) in current)
        {
            if (!_sessions.TryGetValue(sessionId, out var previous))
            {
                added.Add(session);
            }
            else if (!previous.Equals(session))
            {
                removed.Add(previous);
                added.Add(session);
            }
        }

        foreach (var (sessionId, previous) in _sessions)
        {
            if (!current.ContainsKey(sessionId))
            {
                removed.Add(previous);
            }
        }

        _sessions = current;
        if (!_sessionsInitialized)
        {
            _sessionsInitialized = true;
            if (current.Count > 0)
            {
                LogFoundSessions(current.Values);
            }
            else
            {
                _logger.LogInformation(
                    "Сессии ребёнка не найдены: слежение ожидает входа пользователя.");
            }

            return current.Keys.ToHashSet();
        }

        if (removed.Count > 0)
        {
            _logger.LogInformation(
                "Завершены сессии ребёнка: {Sessions}.",
                FormatSessions(removed));
        }

        if (added.Count > 0)
        {
            LogFoundSessions(added);
        }

        return current.Keys.ToHashSet();
    }

    private bool ObserveTelemetry(
        IReadOnlyList<AgentReport> reports,
        IReadOnlySet<int> monitoredSessionIds,
        DateTimeOffset nowUtc)
    {
        var telemetryAvailable = false;
        if (monitoredSessionIds.Count > 0)
        {
            foreach (var report in reports)
            {
                if (report is null || !monitoredSessionIds.Contains(report.SessionId))
                {
                    continue;
                }

                var age = nowUtc - report.ReceivedAt;
                if (age >= TimeSpan.Zero && age <= _agentTelemetryOptions.ReportTimeout)
                {
                    telemetryAvailable = true;
                    break;
                }
            }
        }
        else
        {
            // Без сессий ребёнка режим учёта не определён; при появлении сессии
            // зафиксируем текущее состояние заново.
            _telemetryAvailable = null;
            return false;
        }

        var previous = _telemetryAvailable;
        _telemetryAvailable = telemetryAvailable;
        if (previous == telemetryAvailable)
        {
            return telemetryAvailable;
        }

        if (telemetryAvailable)
        {
            if (previous == false)
            {
                _logger.LogInformation(
                    "Получен свежий отчёт агента: резервный учёт завершён, телеметрия восстановлена.");
            }
            else
            {
                _logger.LogInformation(
                    "Телеметрия агента активна: учёт ведётся по свежим отчётам агента.");
            }
        }
        else
        {
            _logger.LogInformation(
                "Свежих отчётов агента нет (таймаут {ReportTimeout}): включён резервный учёт " +
                "по запущенным процессам.",
                _agentTelemetryOptions.ReportTimeout);
        }

        return telemetryAvailable;
    }

    private void ObserveScreenLock(UsageTickPlan plan, bool telemetryAvailable)
    {
        var screenLockPaused = telemetryAvailable
                               && plan.PauseReason == UsagePauseReason.ScreenLocked;
        var previous = _screenLockPaused;
        _screenLockPaused = screenLockPaused;

        if (screenLockPaused && previous != true)
        {
            _logger.LogInformation("Учёт приостановлен: экран заблокирован.");
        }
        else if (!screenLockPaused && previous == true)
        {
            _logger.LogInformation("Пауза из-за блокировки экрана снята, учёт возобновлён.");
        }
    }

    private void ObserveLimit(TimeGuardStatus status)
    {
        var exhausted = status.IsExhausted;
        var previous = _limitExhausted;
        _limitExhausted = exhausted;

        if (exhausted && previous != true)
        {
            _logger.LogInformation(
                "Дневной лимит исчерпан: израсходовано {Spent}, лимит {Limit}, остаток {Remaining}, " +
                "бонус {Bonus}.",
                status.Spent,
                status.Limit,
                status.Remaining,
                status.Bonus);
        }
        else if (!exhausted && previous == true)
        {
            _logger.LogInformation(
                "Ограничение по дневному лимиту снято: доступно {Remaining} (израсходовано {Spent}, " +
                "лимит {Limit}, бонус {Bonus}).",
                status.Remaining,
                status.Spent,
                status.Limit,
                status.Bonus);
        }
    }

    private void LogFoundSessions(IEnumerable<UserSessionInfo> sessions)
    {
        _logger.LogInformation(
            "Найдены сессии ребёнка: {Sessions}.",
            FormatSessions(sessions));
    }

    private static string FormatSessions(IEnumerable<UserSessionInfo> sessions)
    {
        return string.Join(
            "; ",
            sessions
                .OrderBy(session => session.SessionId)
                .Select(session => string.IsNullOrWhiteSpace(session.Sid)
                    ? $"сессия {session.SessionId}, пользователь {session.UserName}"
                    : $"сессия {session.SessionId}, пользователь {session.UserName}, SID {session.Sid}"));
    }
}
