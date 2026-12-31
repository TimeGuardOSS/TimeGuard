using TimeGuard.Core;

namespace TimeGuard.Service.Agents;

/// <summary>Процессы агента, найденные в одной сессии ребёнка.</summary>
internal sealed class AgentSessionProcesses
{
    public RunningProcess? Expected { get; set; }

    public List<RunningProcess> Foreign { get; } = [];
}

/// <summary>
/// Классифицирует процессы сессий ребёнка для супервизора агента: ожидаемый путь
/// и то же имя файла из другого пути. Процессы вне сессий ребёнка, без пути и с
/// другими именами файлов игнорируются.
/// </summary>
internal static class AgentProcessMatcher
{
    public static Dictionary<int, AgentSessionProcesses> Find(
        IReadOnlyList<RunningProcess> processes,
        IReadOnlySet<int> monitoredIds,
        string normalizedExecutablePath)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(monitoredIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedExecutablePath);

        var expectedFileName = GetFileName(normalizedExecutablePath);
        var result = new Dictionary<int, AgentSessionProcesses>();
        foreach (var process in processes)
        {
            if (process is null
                || !monitoredIds.Contains(process.SessionId)
                || string.IsNullOrWhiteSpace(process.ExecutablePath))
            {
                continue;
            }

            string normalizedPath;
            try
            {
                normalizedPath = PathNormalizer.Normalize(process.ExecutablePath);
            }
            catch (ArgumentException)
            {
                continue;
            }

            var isExpected = string.Equals(
                normalizedPath,
                normalizedExecutablePath,
                StringComparison.OrdinalIgnoreCase);
            var isForeign = !isExpected
                            && string.Equals(
                                GetFileName(normalizedPath),
                                expectedFileName,
                                StringComparison.OrdinalIgnoreCase);
            if (!isExpected && !isForeign)
            {
                continue;
            }

            if (!result.TryGetValue(process.SessionId, out var sessionProcesses))
            {
                sessionProcesses = new AgentSessionProcesses();
                result[process.SessionId] = sessionProcesses;
            }

            if (isExpected)
            {
                if (sessionProcesses.Expected is null
                    || process.ProcessId < sessionProcesses.Expected.ProcessId)
                {
                    sessionProcesses.Expected = process;
                }
            }
            else
            {
                sessionProcesses.Foreign.Add(process);
            }
        }

        foreach (var sessionProcesses in result.Values)
        {
            sessionProcesses.Foreign.Sort((left, right) => left.ProcessId.CompareTo(right.ProcessId));
        }

        return result;
    }

    private static string GetFileName(string normalizedPath)
    {
        var separator = normalizedPath.LastIndexOf('\\');
        return separator >= 0 ? normalizedPath[(separator + 1)..] : normalizedPath;
    }
}
