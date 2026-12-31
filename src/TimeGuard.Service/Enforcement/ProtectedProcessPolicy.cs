using TimeGuard.Core;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Дополнительные защитные проверки перед принудительным закрытием. Не трогает
/// системные PID 0–4, саму службу и её процесс, защищённые исполняемые файлы
/// (например, агент TimeGuard), сессию 0 и чужие сессии, процессы без пути,
/// критические системные процессы (по имени и владельцу) и безлимитные
/// приложения по актуальным правилам.
/// </summary>
public sealed class ProtectedProcessPolicy
{
    private const int FirstNormalProcessId = 5;
    private const string ServiceExecutableName = "TimeGuardSvc.exe";

    private readonly int _serviceProcessId;
    private readonly HashSet<string> _protectedPaths;

    public ProtectedProcessPolicy(
        int serviceProcessId,
        IEnumerable<string>? protectedExecutablePaths = null)
    {
        if (serviceProcessId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(serviceProcessId),
                serviceProcessId,
                "Идентификатор процесса службы должен быть положительным.");
        }

        _serviceProcessId = serviceProcessId;
        _protectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (protectedExecutablePaths is not null)
        {
            foreach (var path in protectedExecutablePaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    throw new ArgumentException(
                        "Список защищённых исполняемых файлов содержит пустой элемент.",
                        nameof(protectedExecutablePaths));
                }

                _protectedPaths.Add(PathNormalizer.Normalize(path));
            }
        }
    }

    /// <summary>
    /// Возвращает true, если процесс службы защищён: системный или служебный PID,
    /// сессия вне сессий ребёнка, нет пути, защищённый путь агента/службы, системный
    /// процесс/владелец или безлимитное приложение по текущим правилам.
    /// </summary>
    public bool IsProtected(
        RunningProcess process,
        IReadOnlySet<int> monitoredSessionIds,
        AppRuleMatcher matcher)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(monitoredSessionIds);
        ArgumentNullException.ThrowIfNull(matcher);
        return IsProtected(process, monitoredSessionIds, matcher.CreateResolver([process]));
    }

    /// <summary>
    /// Возвращает true, если процесс защищён, включая наследование безлимита
    /// от предков по эффективному статусу из <paramref name="resolver"/>.
    /// </summary>
    public bool IsProtected(
        RunningProcess process,
        IReadOnlySet<int> monitoredSessionIds,
        ProcessStatusResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(monitoredSessionIds);
        ArgumentNullException.ThrowIfNull(resolver);

        if (process.ProcessId < FirstNormalProcessId
            || process.ProcessId == _serviceProcessId
            || process.SessionId <= 0
            || !monitoredSessionIds.Contains(process.SessionId)
            || string.IsNullOrWhiteSpace(process.ExecutablePath))
        {
            return true;
        }

        if (SystemProcessPolicy.IsSystemProcess(process.ExecutablePath, process.Owner)
            || string.Equals(GetFileName(process.ExecutablePath), ServiceExecutableName, StringComparison.OrdinalIgnoreCase)
            || IsProtectedExecutable(process.ExecutablePath))
        {
            return true;
        }

        return resolver.Resolve(process).Status == AppStatus.Unlimited;
    }

    public bool IsProtected(
        RunningProcess process,
        MonitoringSnapshot snapshot,
        AppRuleMatcher matcher)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(matcher);
        return IsProtected(
            process,
            MonitoredSessionPolicy.GetMonitoredSessionIds(snapshot.Sessions),
            matcher.CreateResolver(snapshot.Processes));
    }

    public bool IsProtected(
        RunningProcess process,
        MonitoringSnapshot snapshot,
        ProcessStatusResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(resolver);
        return IsProtected(
            process,
            MonitoredSessionPolicy.GetMonitoredSessionIds(snapshot.Sessions),
            resolver);
    }

    private bool IsProtectedExecutable(string path)
    {
        if (_protectedPaths.Count == 0)
        {
            return false;
        }

        try
        {
            return _protectedPaths.Contains(PathNormalizer.Normalize(path));
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string GetFileName(string path)
    {
        var index = path.LastIndexOfAny(['\\', '/']);
        return index >= 0 ? path[(index + 1)..] : path;
    }
}
