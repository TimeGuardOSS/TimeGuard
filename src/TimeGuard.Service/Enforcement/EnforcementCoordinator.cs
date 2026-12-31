using Microsoft.Extensions.Logging;
using TimeGuard.Core;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Неблокирующий координатор принуждения. На каждом тике строит план закрытия,
/// отправляет WM_CLOSE новым целям и запоминает дедлайн, а после истечения таймаута
/// поручает принудительное завершение дерева <see cref="ProcessClosureExecutor"/>.
/// Состояние ожидания хранится между тиками; координатор не спит и не ждёт
/// завершения процессов. Защитные проверки повторяются перед мягким закрытием
/// и перед принудительным завершением каждого процесса дерева.
/// </summary>
public sealed class EnforcementCoordinator : IForbiddenLaunchSource
{
    private readonly IWindowCloser _windowCloser;
    private readonly ProtectedProcessPolicy _policy;
    private readonly EnforcementOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ProcessClosureExecutor _closureExecutor;
    private readonly ILogger<EnforcementCoordinator> _logger;
    private readonly object _sync = new();
    private readonly Dictionary<int, PendingClosure> _pending = new();
    private readonly Dictionary<int, RunningProcess> _reportedForbidden = new();
    private readonly List<ForbiddenLaunchAttempt> _newForbiddenAttempts = [];

    private sealed record PendingClosure(
        RunningProcess Process,
        EnforcementReason Reason,
        DateTimeOffset Deadline)
    {
        public int ProcessId => Process.ProcessId;

        public string Path => Process.ExecutablePath ?? string.Empty;
    }

    public EnforcementCoordinator(
        IWindowCloser windowCloser,
        IProcessTerminator processTerminator,
        ProtectedProcessPolicy policy,
        EnforcementOptions options,
        TimeProvider timeProvider,
        ILogger<EnforcementCoordinator> logger)
    {
        _windowCloser = windowCloser ?? throw new ArgumentNullException(nameof(windowCloser));
        ArgumentNullException.ThrowIfNull(processTerminator);
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _options.Validate();
        _closureExecutor = new ProcessClosureExecutor(
            processTerminator,
            _policy,
            _options,
            _logger);
    }

    /// <summary>Количество процессов, ожидающих истечения таймаута мягкого закрытия.</summary>
    internal int PendingCount
    {
        get
        {
            lock (_sync)
            {
                return _pending.Count;
            }
        }
    }

    /// <summary>
    /// Отменяет ожидающие закрытия при включении паузы контроля: приложения не должны
    /// закрываться, пока действует пауза.
    /// </summary>
    public void ClearPending()
    {
        lock (_sync)
        {
            _pending.Clear();
            _reportedForbidden.Clear();
        }
    }

    public IReadOnlyList<ForbiddenLaunchAttempt> DrainForbiddenLaunchAttempts()
    {
        lock (_sync)
        {
            if (_newForbiddenAttempts.Count == 0)
            {
                return [];
            }

            var attempts = _newForbiddenAttempts.ToArray();
            _newForbiddenAttempts.Clear();
            return attempts;
        }
    }

    /// <summary>Выполняет один неблокирующий шаг принуждения по текущему снимку мониторинга.</summary>
    public void Apply(MonitoringSnapshot snapshot, AppRuleMatcher matcher, bool isExhausted)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(matcher);
        Apply(snapshot, matcher.CreateResolver(snapshot.Processes), isExhausted);
    }

    public void Apply(MonitoringSnapshot snapshot, ProcessStatusResolver resolver, bool isExhausted)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(resolver);

        var now = _timeProvider.GetUtcNow();
        lock (_sync)
        {
            var monitoredSessionIds = MonitoredSessionPolicy.GetMonitoredSessionIds(snapshot.Sessions);
            var plan = EnforcementPlanner.CreatePlan(snapshot, resolver, isExhausted);

            var targets = new Dictionary<int, EnforcementTarget>();
            foreach (var target in plan.Targets)
            {
                if (_policy.IsProtected(target.Process, monitoredSessionIds, resolver))
                {
                    _logger.LogDebug(
                        "Процесс {Path} (PID {ProcessId}) пропущен принуждением: защищён правилами безопасности.",
                        target.Process.ExecutablePath,
                        target.Process.ProcessId);
                    continue;
                }

                targets[target.Process.ProcessId] = target;
            }

            foreach (var (processId, previous) in _reportedForbidden.ToArray())
            {
                if (targets.TryGetValue(processId, out var current)
                    && current.Reason == EnforcementReason.ForbiddenApp
                    && ProcessIdentityGuard.Matches(
                        previous,
                        current.Process.SessionId,
                        current.Process.StartTime,
                        current.Process.ExecutablePath))
                {
                    continue;
                }

                _reportedForbidden.Remove(processId);
            }

            foreach (var target in targets.Values)
            {
                if (target.Reason != EnforcementReason.ForbiddenApp)
                {
                    continue;
                }

                var reportedProcess = target.Process;
                if (_reportedForbidden.TryGetValue(reportedProcess.ProcessId, out var previous)
                    && ProcessIdentityGuard.Matches(
                        previous,
                        reportedProcess.SessionId,
                        reportedProcess.StartTime,
                        reportedProcess.ExecutablePath))
                {
                    continue;
                }

                _reportedForbidden[reportedProcess.ProcessId] = reportedProcess;
                if (!string.IsNullOrWhiteSpace(reportedProcess.ExecutablePath))
                {
                    _newForbiddenAttempts.Add(new ForbiddenLaunchAttempt(
                        reportedProcess.ExecutablePath,
                        reportedProcess.SessionId,
                        reportedProcess.ProcessId,
                        now));
                }

                _logger.LogInformation(
                    "Обнаружен запуск запрещённого приложения {Path} (PID {ProcessId}, сессия {SessionId}): " +
                    "правила запрещают его запуск.",
                    reportedProcess.ExecutablePath,
                    reportedProcess.ProcessId,
                    reportedProcess.SessionId);
            }

            foreach (var pending in _pending.Values.ToArray())
            {
                if (targets.TryGetValue(pending.ProcessId, out var current)
                    && ProcessIdentityGuard.Matches(
                        pending.Process,
                        current.Process.SessionId,
                        current.Process.StartTime,
                        current.Process.ExecutablePath))
                {
                    continue;
                }

                _pending.Remove(pending.ProcessId);
                _logger.LogDebug(
                    "Ожидание закрытия процесса {Path} (PID {ProcessId}) снято: процесс завершился, " +
                    "заменён другим процессом с тем же PID или больше не подлежит закрытию.",
                    pending.Path,
                    pending.ProcessId);
            }

            foreach (var target in plan.Targets)
            {
                var process = target.Process;
                if (!targets.ContainsKey(process.ProcessId)
                    || _pending.ContainsKey(process.ProcessId))
                {
                    continue;
                }

                WindowCloseResult closeResult;
                try
                {
                    closeResult = _windowCloser.CloseWindows(process.ProcessId);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Не удалось отправить WM_CLOSE приложению {Path} (PID {ProcessId}).",
                        process.ExecutablePath,
                        process.ProcessId);
                    closeResult = new WindowCloseResult(0, 0, 1);
                }

                var deadline = now + _options.CloseTimeout;
                _pending[process.ProcessId] = new PendingClosure(
                    process,
                    target.Reason,
                    deadline);

                _logger.LogInformation(
                    "Мягкое закрытие приложения {Path} (PID {ProcessId}, причина {Reason}): " +
                    "окон {WindowsMatched}, отправлено WM_CLOSE {MessagesPosted}, ошибок {Failed}, " +
                    "помощник сессии {HelperStarted}; принудительное завершение не позднее {Deadline:O}.",
                    process.ExecutablePath,
                    process.ProcessId,
                    target.Reason,
                    closeResult.WindowsMatched,
                    closeResult.MessagesPosted,
                    closeResult.Failed,
                    closeResult.HelperStarted,
                    deadline);
            }

            var expired = _pending.Values
                .Where(pending => targets.ContainsKey(pending.ProcessId) && pending.Deadline <= now)
                .OrderBy(pending => pending.Deadline)
                .ThenBy(pending => pending.ProcessId)
                .ToArray();

            foreach (var pending in expired)
            {
                _pending.Remove(pending.ProcessId);
                var target = targets[pending.ProcessId];
                _closureExecutor.Execute(
                    snapshot,
                    resolver,
                    target,
                    pending.Reason,
                    monitoredSessionIds);
            }
        }
    }
}
