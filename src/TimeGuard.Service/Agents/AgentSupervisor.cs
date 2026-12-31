using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Agents;

/// <summary>
/// Фоновая служба сопровождения агента. С интервалом <see cref="AgentOptions.CheckInterval"/>
/// находит интерактивные сессии ребёнка через <see cref="IUserSessionProvider"/>, проверяет
/// наличие процесса <c>TimeGuard.App.exe</c> в каждой сессии облегчённым запросом путей
/// через <see cref="IProcessPathProvider"/> и при отсутствии или падении запускает его
/// через <see cref="IAgentProcessLauncher"/>. Процессы не дублируются:
/// запуск выполняется только если процесс не найден, и не чаще
/// <see cref="AgentOptions.RestartDelay"/> после предыдущей попытки. Сессия 0,
/// администраторы и неинтерактивные сессии пропускаются. Повторные ошибки не пишутся
/// в лог на каждой проверке.
/// </summary>
/// <remarks>
/// Дополнительно супервизор следит за живостью агента по свежей телеметрии
/// (<see cref="IAgentTelemetryStore"/>): если ожидаемый процесс не присылает отчётов
/// дольше <see cref="AgentOptions.HealthTimeout"/>, он завершается через
/// <see cref="IProcessTerminator"/> и запускается заново после исчезновения процесса.
/// Агент с тем же именем файла, но из другого пути, считается устаревшим: он также
/// завершается, а установленный агент не запускается, пока устаревший процесс жив.
/// </remarks>
internal sealed class AgentSupervisor : BackgroundService
{
    private readonly IUserSessionProvider _sessionProvider;
    private readonly IProcessPathProvider _processProvider;
    private readonly IAgentProcessLauncher _launcher;
    private readonly IAgentTelemetryStore _telemetryStore;
    private readonly IProcessTerminator _processTerminator;
    private readonly AgentOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AgentSupervisor> _logger;
    private readonly string _normalizedExecutablePath;
    private readonly Dictionary<int, SessionState> _sessionStates = new();
    private bool _sessionErrorLogged;
    private bool _processErrorLogged;

    public AgentSupervisor(
        IUserSessionProvider sessionProvider,
        IProcessPathProvider processProvider,
        IAgentProcessLauncher launcher,
        IAgentTelemetryStore telemetryStore,
        IProcessTerminator processTerminator,
        AgentOptions options,
        TimeProvider timeProvider,
        ILogger<AgentSupervisor> logger)
    {
        _sessionProvider = sessionProvider ?? throw new ArgumentNullException(nameof(sessionProvider));
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _telemetryStore = telemetryStore ?? throw new ArgumentNullException(nameof(telemetryStore));
        _processTerminator = processTerminator ?? throw new ArgumentNullException(nameof(processTerminator));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _options.Validate();
        try
        {
            _normalizedExecutablePath = PathNormalizer.Normalize(_options.ExecutablePath);
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException(
                "Путь к исполняемому файлу агента должен быть абсолютным путём Windows.",
                nameof(options),
                ex);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Супервизор агента запущен: путь {AgentPath}, интервал проверки {CheckInterval}, " +
            "задержка перезапуска {RestartDelay}, таймаут живости {HealthTimeout}.",
            _options.ExecutablePath,
            _options.CheckInterval,
            _options.RestartDelay,
            _options.HealthTimeout);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    CheckOnce();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Ошибка на шаге проверки агента.");
                }

                try
                {
                    await Task.Delay(_options.CheckInterval, _timeProvider, stoppingToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            _logger.LogInformation("Супервизор агента остановлен.");
        }
    }

    /// <summary>
    /// Один шаг проверки: получить сессии ребёнка, определить запущенных агентов,
    /// проверить живость и завершить зависшие/устаревшие процессы, затем запустить
    /// отсутствующих с учётом задержки перезапуска.
    /// </summary>
    internal void CheckOnce()
    {
        var now = _timeProvider.GetUtcNow();

        IReadOnlyList<UserSessionInfo> sessions;
        try
        {
            sessions = _sessionProvider.GetSessions()
                       ?? throw new InvalidOperationException("Провайдер сессий вернул null.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSessionErrorOnce(ex);
            return;
        }

        _sessionErrorLogged = false;
        var monitoredSessions = BuildMonitoredSessions(sessions);
        PruneStaleSessions(monitoredSessions);

        if (monitoredSessions.Count == 0)
        {
            _processErrorLogged = false;
            return;
        }

        IReadOnlySet<int> monitoredIds = new HashSet<int>(monitoredSessions.Keys);
        IReadOnlyList<RunningProcess> processes;
        try
        {
            processes = _processProvider.GetProcessPaths(monitoredIds)
                        ?? throw new InvalidOperationException("Провайдер процессов вернул null.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Без достоверного списка процессов нельзя исключить дубль агента.
            LogProcessErrorOnce(ex);
            return;
        }

        _processErrorLogged = false;
        var sessionProcesses = AgentProcessMatcher.Find(
            processes,
            monitoredIds,
            _normalizedExecutablePath);

        foreach (var session in monitoredSessions.Values.OrderBy(item => item.SessionId))
        {
            ProcessSession(
                session,
                sessionProcesses.GetValueOrDefault(session.SessionId),
                now);
        }
    }

    private static Dictionary<int, UserSessionInfo> BuildMonitoredSessions(
        IReadOnlyList<UserSessionInfo> sessions)
    {
        var result = new Dictionary<int, UserSessionInfo>();
        foreach (var session in sessions)
        {
            if (MonitoredSessionPolicy.IsMonitored(session)
                && !result.ContainsKey(session.SessionId))
            {
                result[session.SessionId] = session;
            }
        }

        return result;
    }

    private void PruneStaleSessions(IReadOnlyDictionary<int, UserSessionInfo> monitoredSessions)
    {
        foreach (var sessionId in _sessionStates.Keys.ToArray())
        {
            var state = _sessionStates[sessionId];
            if (!monitoredSessions.TryGetValue(sessionId, out var current)
                || !BelongsToSameUser(state, current))
            {
                _sessionStates.Remove(sessionId);
            }
        }
    }

    private static bool BelongsToSameUser(SessionState state, UserSessionInfo current)
    {
        if (!string.Equals(state.UserName, current.UserName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(state.Sid) && !string.IsNullOrEmpty(current.Sid))
        {
            return string.Equals(state.Sid, current.Sid, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private void ProcessSession(
        UserSessionInfo session,
        AgentSessionProcesses? processes,
        DateTimeOffset now)
    {
        if (!_sessionStates.TryGetValue(session.SessionId, out var state))
        {
            state = new SessionState(session.SessionId, session.UserName, session.Sid);
            _sessionStates[session.SessionId] = state;
        }

        var expected = processes?.Expected;
        var foreign = processes?.Foreign ?? [];
        ProcessExpectedProcess(session, state, expected, now);
        ProcessForeignProcesses(session, state, foreign, now);

        if (expected is null && foreign.Count == 0 && now >= state.NextLaunchAtUtc)
        {
            LaunchAgent(session, state, now);
        }
    }

    private void ProcessExpectedProcess(
        UserSessionInfo session,
        SessionState state,
        RunningProcess? process,
        DateTimeOffset now)
    {
        if (process is null)
        {
            state.TrackedExpectedProcess = null;
            state.NoTelemetrySinceUtc = null;
            state.NextExpectedTerminationAtUtc = DateTimeOffset.MinValue;
            state.ExpectedStaleWarningLogged = false;
            state.ExpectedTerminationFailureLogged = false;

            if (state.SeenRunning)
            {
                // Агент завершился или был закрыт: перезапуск после задержки.
                state.SeenRunning = false;
                ScheduleRestart(state, now);
            }

            return;
        }

        var isNewProcess = state.TrackedExpectedProcess is null
                           || !ProcessIdentityGuard.Matches(
                               state.TrackedExpectedProcess,
                               process.SessionId,
                               process.StartTime,
                               process.ExecutablePath);
        if (isNewProcess)
        {
            state.TrackedExpectedProcess = process;
            state.SeenRunning = true;
            state.NoTelemetrySinceUtc = null;
            state.NextExpectedTerminationAtUtc = DateTimeOffset.MinValue;
            state.ExpectedStaleWarningLogged = false;
            state.ExpectedTerminationFailureLogged = false;
            state.UnconfirmedLaunches = 0;
            state.NextLaunchAtUtc = DateTimeOffset.MinValue;

            if (!state.EverStarted)
            {
                state.EverStarted = true;
                _logger.LogInformation(
                    "Агент уже работает в сессии {SessionId} ({UserName}).",
                    session.SessionId,
                    session.UserName);
            }
        }
        else
        {
            state.TrackedExpectedProcess = process;
        }

        if (_telemetryStore.HasFreshReport(session.SessionId))
        {
            state.NoTelemetrySinceUtc = null;
            state.NextExpectedTerminationAtUtc = DateTimeOffset.MinValue;
            state.ExpectedStaleWarningLogged = false;
            state.ExpectedTerminationFailureLogged = false;
            return;
        }

        state.NoTelemetrySinceUtc ??= now;
        if (now - state.NoTelemetrySinceUtc.Value < _options.HealthTimeout)
        {
            return;
        }

        if (!state.ExpectedStaleWarningLogged)
        {
            state.ExpectedStaleWarningLogged = true;
            _logger.LogWarning(
                "Агент {AgentPath} (PID {ProcessId}, сессия {SessionId}) не присылает свежих " +
                "отчётов дольше {HealthTimeout}: перезапускаем процесс.",
                _options.ExecutablePath,
                process.ProcessId,
                session.SessionId,
                _options.HealthTimeout);
        }

        if (now < state.NextExpectedTerminationAtUtc)
        {
            return;
        }

        state.NextExpectedTerminationAtUtc = now + _options.HealthTimeout;
        var attempt = Terminate(process);
        if (attempt.Exception is not null)
        {
            if (!state.ExpectedTerminationFailureLogged)
            {
                state.ExpectedTerminationFailureLogged = true;
                _logger.LogWarning(
                    attempt.Exception,
                    "Не удалось завершить зависший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}): " +
                    "исключение при завершении.",
                    _options.ExecutablePath,
                    process.ProcessId,
                    session.SessionId);
            }

            return;
        }

        var result = attempt.Result;
        if (result is null)
        {
            if (!state.ExpectedTerminationFailureLogged)
            {
                state.ExpectedTerminationFailureLogged = true;
                _logger.LogWarning(
                    "Не удалось завершить зависший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}): " +
                    "терминатор вернул пустой результат.",
                    _options.ExecutablePath,
                    process.ProcessId,
                    session.SessionId);
            }

            return;
        }

        switch (result.Outcome)
        {
            case ProcessTerminationOutcome.Terminated:
                _logger.LogDebug(
                    "Зависший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}) завершён.",
                    _options.ExecutablePath,
                    process.ProcessId,
                    session.SessionId);
                break;
            case ProcessTerminationOutcome.AlreadyExited:
            case ProcessTerminationOutcome.IdentityMismatch:
                _logger.LogDebug(
                    "Зависший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}) не завершён: {Outcome}.",
                    _options.ExecutablePath,
                    process.ProcessId,
                    session.SessionId,
                    result.Outcome);
                break;
            default:
                if (!state.ExpectedTerminationFailureLogged)
                {
                    state.ExpectedTerminationFailureLogged = true;
                    _logger.LogWarning(
                        "Не удалось завершить зависший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}): " +
                        "{Outcome}, ошибка Win32 {ErrorCode}.",
                        _options.ExecutablePath,
                        process.ProcessId,
                        session.SessionId,
                        result.Outcome,
                        result.ErrorCode);
                }

                break;
        }
    }

    private void ProcessForeignProcesses(
        UserSessionInfo session,
        SessionState state,
        IReadOnlyList<RunningProcess> foreign,
        DateTimeOffset now)
    {
        if (foreign.Count == 0)
        {
            if (state.SeenForeign)
            {
                state.SeenForeign = false;
                ScheduleRestart(state, now);
            }

            state.ActiveForeignKeys.Clear();
            state.LoggedForeignWarningKeys.Clear();
            state.ForeignTerminationFailureKeys.Clear();
            state.NextForeignTerminationAtUtc = DateTimeOffset.MinValue;
            return;
        }

        state.SeenForeign = true;
        var currentKeys = new HashSet<ProcessKey>();
        foreach (var process in foreign)
        {
            currentKeys.Add(GetProcessKey(process));
        }

        state.LoggedForeignWarningKeys.RemoveWhere(key => !currentKeys.Contains(key));
        state.ForeignTerminationFailureKeys.RemoveWhere(key => !currentKeys.Contains(key));

        var hadActiveProcess = state.ActiveForeignKeys.Overlaps(currentKeys);
        state.ActiveForeignKeys.Clear();
        state.ActiveForeignKeys.UnionWith(currentKeys);
        if (!hadActiveProcess)
        {
            state.NextForeignTerminationAtUtc = DateTimeOffset.MinValue;
        }

        foreach (var process in foreign)
        {
            var key = GetProcessKey(process);
            if (state.LoggedForeignWarningKeys.Add(key))
            {
                _logger.LogWarning(
                    "В сессии {SessionId} ({UserName}) найден агент из другого пути {AgentPath} " +
                    "(PID {ProcessId}): ожидаемый путь {ExpectedPath}; завершаем устаревший процесс.",
                    session.SessionId,
                    session.UserName,
                    process.ExecutablePath,
                    process.ProcessId,
                    _options.ExecutablePath);
            }
        }

        if (now < state.NextForeignTerminationAtUtc)
        {
            return;
        }

        state.NextForeignTerminationAtUtc = now + _options.HealthTimeout;
        foreach (var process in foreign)
        {
            var key = GetProcessKey(process);
            var attempt = Terminate(process);
            if (attempt.Exception is not null)
            {
                if (state.ForeignTerminationFailureKeys.Add(key))
                {
                    _logger.LogWarning(
                        attempt.Exception,
                        "Не удалось завершить устаревший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}): " +
                        "исключение при завершении.",
                        process.ExecutablePath,
                        process.ProcessId,
                        session.SessionId);
                }

                continue;
            }

            var result = attempt.Result;
            if (result is null)
            {
                if (state.ForeignTerminationFailureKeys.Add(key))
                {
                    _logger.LogWarning(
                        "Не удалось завершить устаревший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}): " +
                        "терминатор вернул пустой результат.",
                        process.ExecutablePath,
                        process.ProcessId,
                        session.SessionId);
                }

                continue;
            }

            switch (result.Outcome)
            {
                case ProcessTerminationOutcome.Terminated:
                    _logger.LogDebug(
                        "Устаревший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}) завершён.",
                        process.ExecutablePath,
                        process.ProcessId,
                        session.SessionId);
                    break;
                case ProcessTerminationOutcome.AlreadyExited:
                case ProcessTerminationOutcome.IdentityMismatch:
                    _logger.LogDebug(
                        "Устаревший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}) не завершён: {Outcome}.",
                        process.ExecutablePath,
                        process.ProcessId,
                        session.SessionId,
                        result.Outcome);
                    break;
                default:
                    if (state.ForeignTerminationFailureKeys.Add(key))
                    {
                        _logger.LogWarning(
                            "Не удалось завершить устаревший агент {AgentPath} (PID {ProcessId}, сессия {SessionId}): " +
                            "{Outcome}, ошибка Win32 {ErrorCode}.",
                            process.ExecutablePath,
                            process.ProcessId,
                            session.SessionId,
                            result.Outcome,
                            result.ErrorCode);
                    }

                    break;
            }
        }
    }

    private TerminationAttempt Terminate(RunningProcess process)
    {
        try
        {
            return new TerminationAttempt(_processTerminator.Terminate(process), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new TerminationAttempt(null, ex);
        }
    }

    private void ScheduleRestart(SessionState state, DateTimeOffset now)
    {
        var restartAt = now + _options.RestartDelay;
        if (restartAt > state.NextLaunchAtUtc)
        {
            state.NextLaunchAtUtc = restartAt;
        }
    }

    private void LaunchAgent(UserSessionInfo session, SessionState state, DateTimeOffset now)
    {
        var isRestart = state.EverStarted;
        var launched = false;
        var errorCode = 0;
        Exception? launchException = null;

        try
        {
            launched = _launcher.TryLaunch(session.SessionId, _options.ExecutablePath, out errorCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            launchException = ex;
        }

        state.NextLaunchAtUtc = now + _options.RestartDelay;

        if (launched)
        {
            state.EverStarted = true;
            state.LastLoggedErrorCode = null;
            state.UnconfirmedLaunches = Math.Min(state.UnconfirmedLaunches + 1, 31);
            state.NextLaunchAtUtc = now + GetLaunchRetryDelay(state.UnconfirmedLaunches);

            if (isRestart)
            {
                _logger.LogInformation(
                    "Агент перезапущен в сессии {SessionId} ({UserName}): {AgentPath}.",
                    session.SessionId,
                    session.UserName,
                    _options.ExecutablePath);
            }
            else
            {
                _logger.LogInformation(
                    "Агент запущен в сессии {SessionId} ({UserName}): {AgentPath}.",
                    session.SessionId,
                    session.UserName,
                    _options.ExecutablePath);
            }

            return;
        }

        if (launchException is not null)
        {
            if (state.LastLoggedErrorCode is not null)
            {
                return;
            }

            state.LastLoggedErrorCode = -1;
            _logger.LogWarning(
                launchException,
                "Не удалось запустить агента {AgentPath} в сессии {SessionId} ({UserName}): " +
                "исключение при запуске.",
                _options.ExecutablePath,
                session.SessionId,
                session.UserName);
            return;
        }

        if (state.LastLoggedErrorCode == errorCode)
        {
            return;
        }

        state.LastLoggedErrorCode = errorCode;
        _logger.LogWarning(
            "Не удалось запустить агента {AgentPath} в сессии {SessionId} ({UserName}): " +
            "ошибка Win32 {ErrorCode}.",
            _options.ExecutablePath,
            session.SessionId,
            session.UserName,
            errorCode);
    }

    private TimeSpan GetLaunchRetryDelay(int unconfirmedLaunches)
    {
        var delay = _options.RestartDelay;
        for (var index = 1;
             index < unconfirmedLaunches && delay < AgentOptions.MaxRestartDelay;
             index++)
        {
            var nextTicks = delay.Ticks > AgentOptions.MaxRestartDelay.Ticks / 2
                ? AgentOptions.MaxRestartDelay.Ticks
                : delay.Ticks * 2;
            delay = TimeSpan.FromTicks(Math.Min(nextTicks, AgentOptions.MaxRestartDelay.Ticks));
        }

        return delay;
    }

    private static ProcessKey GetProcessKey(RunningProcess process)
    {
        string normalizedPath;
        try
        {
            normalizedPath = process.ExecutablePath is null
                ? string.Empty
                : PathNormalizer.Normalize(process.ExecutablePath);
        }
        catch (ArgumentException)
        {
            normalizedPath = process.ExecutablePath ?? string.Empty;
        }

        return new ProcessKey(process.ProcessId, process.StartTime, normalizedPath);
    }

    private void LogSessionErrorOnce(Exception exception)
    {
        if (_sessionErrorLogged)
        {
            return;
        }

        _sessionErrorLogged = true;
        _logger.LogError(
            exception,
            "Не удалось получить список сессий Windows для проверки агента.");
    }

    private void LogProcessErrorOnce(Exception exception)
    {
        if (_processErrorLogged)
        {
            return;
        }

        _processErrorLogged = true;
        _logger.LogError(
            exception,
            "Не удалось проверить процессы сессий ребёнка для агента.");
    }

    private sealed record TerminationAttempt(
        ProcessTerminationResult? Result,
        Exception? Exception);

    private readonly record struct ProcessKey(
        int ProcessId,
        DateTimeOffset? StartTime,
        string NormalizedPath);

    private sealed class SessionState
    {
        public SessionState(int sessionId, string userName, string? sid)
        {
            SessionId = sessionId;
            UserName = userName;
            Sid = sid;
        }

        public int SessionId { get; }

        public string UserName { get; }

        public string? Sid { get; }

        public bool SeenRunning { get; set; }

        public bool EverStarted { get; set; }

        public DateTimeOffset NextLaunchAtUtc { get; set; } = DateTimeOffset.MinValue;

        public int? LastLoggedErrorCode { get; set; }

        public int UnconfirmedLaunches { get; set; }

        public RunningProcess? TrackedExpectedProcess { get; set; }

        public DateTimeOffset? NoTelemetrySinceUtc { get; set; }

        public DateTimeOffset NextExpectedTerminationAtUtc { get; set; } = DateTimeOffset.MinValue;

        public bool ExpectedStaleWarningLogged { get; set; }

        public bool ExpectedTerminationFailureLogged { get; set; }

        public bool SeenForeign { get; set; }

        public HashSet<ProcessKey> ActiveForeignKeys { get; } = [];

        public HashSet<ProcessKey> LoggedForeignWarningKeys { get; } = [];

        public HashSet<ProcessKey> ForeignTerminationFailureKeys { get; } = [];

        public DateTimeOffset NextForeignTerminationAtUtc { get; set; } = DateTimeOffset.MinValue;
    }
}
