using Microsoft.Extensions.Logging;
using TimeGuard.Core;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Принудительное завершение дерева процессов после истечения таймаута мягкого
/// закрытия: строит актуальный план дерева, повторяет защитные проверки перед
/// каждым процессом, вызывает terminator и логирует итоговые счётчики.
/// </summary>
internal sealed class ProcessClosureExecutor
{
    private readonly IProcessTerminator _processTerminator;
    private readonly ProtectedProcessPolicy _policy;
    private readonly EnforcementOptions _options;
    private readonly ILogger _logger;

    public ProcessClosureExecutor(
        IProcessTerminator processTerminator,
        ProtectedProcessPolicy policy,
        EnforcementOptions options,
        ILogger logger)
    {
        _processTerminator = processTerminator ?? throw new ArgumentNullException(nameof(processTerminator));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public void Execute(
        MonitoringSnapshot snapshot,
        ProcessStatusResolver resolver,
        EnforcementTarget target,
        EnforcementReason reason,
        IReadOnlySet<int> monitoredSessionIds)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(monitoredSessionIds);

        ProcessClosurePlan closurePlan;
        try
        {
            closurePlan = ProcessTreePlanner.CreatePlan(
                snapshot.Processes,
                new EnforcementPlan([target]),
                resolver);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Не удалось построить план завершения дерева процесса {Path} (PID {ProcessId}).",
                target.Process.ExecutablePath,
                target.Process.ProcessId);
            return;
        }

        if (closurePlan.IsEmpty)
        {
            _logger.LogDebug(
                "План завершения дерева процесса {Path} (PID {ProcessId}) пуст.",
                target.Process.ExecutablePath,
                target.Process.ProcessId);
            return;
        }

        var killed = 0;
        var alreadyExited = 0;
        var denied = 0;
        var failed = 0;
        var skipped = 0;

        foreach (var process in closurePlan.Processes)
        {
            if (_policy.IsProtected(process, monitoredSessionIds, resolver))
            {
                skipped++;
                _logger.LogDebug(
                    "Процесс дерева {Path} (PID {ProcessId}) пропущен: защищён правилами безопасности.",
                    process.ExecutablePath,
                    process.ProcessId);
                continue;
            }

            ProcessTerminationResult result;
            try
            {
                result = _processTerminator.Terminate(process);
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogWarning(
                    ex,
                    "Ошибка принудительного завершения процесса {Path} (PID {ProcessId}).",
                    process.ExecutablePath,
                    process.ProcessId);
                continue;
            }

            switch (result.Outcome)
            {
                case ProcessTerminationOutcome.Terminated:
                    killed++;
                    break;
                case ProcessTerminationOutcome.AlreadyExited:
                    alreadyExited++;
                    break;
                case ProcessTerminationOutcome.AccessDenied:
                    denied++;
                    break;
                case ProcessTerminationOutcome.IdentityMismatch:
                    failed++;
                    break;
                case ProcessTerminationOutcome.Failed:
                    failed++;
                    break;
                default:
                    failed++;
                    break;
            }
        }

        _logger.LogInformation(
            "Принудительное завершение после таймаута {Timeout}: {Path} (PID {ProcessId}, причина {Reason}); " +
            "процессов в дереве {Total}, завершено {Killed}, уже завершено {AlreadyExited}, " +
            "отказов в доступе {Denied}, прочих ошибок {Failed}, пропущено {Skipped}.",
            _options.CloseTimeout,
            target.Process.ExecutablePath,
            target.Process.ProcessId,
            reason,
            closurePlan.Processes.Count,
            killed,
            alreadyExited,
            denied,
            failed,
            skipped);

        if (denied > 0 || failed > 0)
        {
            _logger.LogWarning(
                "Не все процессы дерева {Path} (PID {ProcessId}) удалось завершить: " +
                "отказов в доступе {Denied}, прочих ошибок {Failed}.",
                target.Process.ExecutablePath,
                target.Process.ProcessId,
                denied,
                failed);
        }
    }
}
