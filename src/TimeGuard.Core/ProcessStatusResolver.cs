namespace TimeGuard.Core;

/// <summary>
/// Вычисляет эффективный статус процесса по дереву из снимка. Наследование «безлимита»
/// возможно только от явного пользовательского правила <see cref="AppStatus.Unlimited"/>
/// с режимом <see cref="ChildInheritanceMode"/>, отличным от <see cref="ChildInheritanceMode.None"/>;
/// системные правила по умолчанию и защищённые пути источником не являются. Связь предка
/// проверяется по PID, сессии и времени запуска в пределах снимка; отсутствие предка,
/// несовпадение времени запуска и циклы разрывают цепочку. Собственное правило процесса
/// важнее наследования, явное правило <see cref="AppStatus.Normal"/> блокирует наследование.
/// </summary>
public sealed class ProcessStatusResolver
{
    private const int FirstNormalProcessId = 5;

    private readonly Rule[] _rules;
    private readonly string _systemRoot;
    private readonly Dictionary<int, RunningProcess> _processes;
    private readonly HashSet<string> _protectedPaths;
    private readonly HashSet<string> _defaultRulePaths;

    private readonly record struct Rule(
        string? Path,
        string? Hash,
        AppStatus Status,
        ChildInheritanceMode ChildInheritance);

    private readonly record struct Effective(
        AppStatus Status,
        string? SourcePath,
        ChildInheritanceMode SourceMode,
        bool IsExplicitNormal,
        bool HasExplicitRule,
        bool IsInherited)
    {
        public static Effective Normal =>
            new(
                AppStatus.Normal,
                null,
                ChildInheritanceMode.None,
                IsExplicitNormal: false,
                HasExplicitRule: false,
                IsInherited: false);

        public static Effective ExplicitNormal =>
            new(
                AppStatus.Normal,
                null,
                ChildInheritanceMode.None,
                IsExplicitNormal: true,
                HasExplicitRule: true,
                IsInherited: false);
    }

    public ProcessStatusResolver(
        IEnumerable<AppRule> rules,
        IEnumerable<RunningProcess> processes,
        string systemRoot = TimeGuardSettings.DefaultSystemRoot,
        IEnumerable<string>? protectedPaths = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(processes);
        if (string.IsNullOrWhiteSpace(systemRoot))
        {
            throw new ArgumentException("SystemRoot не может быть пустым.", nameof(systemRoot));
        }

        _systemRoot = systemRoot;
        _rules = NormalizeRules(rules, systemRoot);
        _protectedPaths = NormalizeProtectedPaths(protectedPaths, systemRoot);
        _defaultRulePaths = new HashSet<string>(
            DefaultAppRules.Create(systemRoot)
                .Select(rule => rule.Path!)
                .Where(path => !string.IsNullOrWhiteSpace(path)),
            StringComparer.Ordinal);
        _processes = new Dictionary<int, RunningProcess>();
        foreach (var process in processes)
        {
            if (process is null)
            {
                throw new ArgumentException(
                    "Список процессов содержит пустой элемент.",
                    nameof(processes));
            }

            _processes.TryAdd(process.ProcessId, process);
        }
    }

    /// <summary>Возвращает эффективный статус процесса с учётом наследования.</summary>
    public ResolvedProcessStatus Resolve(RunningProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        var effective = ResolveEffective(process, new HashSet<int>());
        return new ResolvedProcessStatus(
            effective.Status,
            effective.IsInherited ? effective.SourcePath : null);
    }

    /// <summary>
    /// Возвращает статус приложения только по собственному пути и хешу, без наследования
    /// от предков. Используется как безопасный резерв, когда PID процесса неизвестен.
    /// </summary>
    public ResolvedProcessStatus ResolveWithoutInheritance(
        string? executablePath,
        string? sha256 = null)
    {
        var own = ClassifyOwn(executablePath, sha256);
        return new ResolvedProcessStatus(own.Status);
    }

    /// <summary>
    /// Возвращает собственные правила приложения без наследования: статус, наличие
    /// совпавшего правила и режим наследования безлимитного правила.
    /// </summary>
    public AppOwnRuleDetails DescribeOwnRule(
        string? executablePath,
        string? sha256 = null)
    {
        var own = ClassifyOwn(executablePath, sha256);
        var mode = own.Status == AppStatus.Unlimited && own.SourcePath is not null
            ? own.SourceMode
            : ChildInheritanceMode.None;
        return new AppOwnRuleDetails(own.Status, own.HasExplicitRule, mode);
    }

    /// <summary>
    /// Проверяет, допускают ли текущие правила наследование статуса для приложения
    /// от указанного источника, и возвращает эффективный статус. Используется, когда
    /// связь «родитель → помощник» уже установлена по снимку процессов, а правила
    /// могли измениться. Собственное правило приложения всегда важнее наследования.
    /// </summary>
    public ResolvedProcessStatus ResolveInheritedFrom(
        string? executablePath,
        string? sha256,
        string? sourcePath,
        string? sourceSha256 = null)
    {
        var own = ClassifyOwn(executablePath, sha256);
        if (own.Status != AppStatus.Normal || own.IsExplicitNormal)
        {
            return new ResolvedProcessStatus(own.Status);
        }

        if (!TryNormalizePath(executablePath, out var childPath)
            || !TryNormalizePath(sourcePath, out var normalizedSource))
        {
            return new ResolvedProcessStatus(AppStatus.Normal);
        }

        var source = ClassifyOwn(normalizedSource, sourceSha256);
        if (source.Status != AppStatus.Unlimited
            || source.SourcePath is null
            || source.SourceMode == ChildInheritanceMode.None
            || !AllowsInheritance(source.SourceMode, source.SourcePath, childPath))
        {
            return new ResolvedProcessStatus(AppStatus.Normal);
        }

        return new ResolvedProcessStatus(AppStatus.Unlimited, source.SourcePath);
    }

    /// <summary>
    /// Возвращает эффективный статус процесса снимка по PID, если PID, сессия и путь
    /// совпадают с отчётом. При несовпадении возвращает null — вызывающий код должен
    /// классифицировать приложение без наследования.
    /// </summary>
    public ResolvedProcessStatus? ResolveProcess(
        int processId,
        int sessionId,
        string? executablePath,
        string? sha256 = null)
    {
        if (processId <= 0
            || sessionId <= 0
            || !_processes.TryGetValue(processId, out var process)
            || process.SessionId != sessionId
            || !TryNormalizePath(executablePath, out var expectedPath)
            || !TryNormalizePath(process.ExecutablePath, out var actualPath)
            || !string.Equals(expectedPath, actualPath, StringComparison.Ordinal))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(sha256))
        {
            if (!Sha256Hash.TryNormalize(sha256, out var expectedHash))
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(process.Sha256)
                && (!Sha256Hash.TryNormalize(process.Sha256, out var actualHash)
                    || !string.Equals(expectedHash, actualHash, StringComparison.Ordinal)))
            {
                return null;
            }
        }

        return Resolve(process);
    }

    private Effective ResolveEffective(RunningProcess process, HashSet<int> visiting)
    {
        var own = ClassifyOwn(process.ExecutablePath, process.Sha256);
        if (own.Status != AppStatus.Normal || own.IsExplicitNormal)
        {
            return own;
        }

        if (process.ProcessId < FirstNormalProcessId
            || process.ParentProcessId < FirstNormalProcessId
            || process.StartTime is null
            || !TryNormalizePath(process.ExecutablePath, out var childPath))
        {
            return Effective.Normal;
        }

        if (!_processes.TryGetValue(process.ParentProcessId, out var parent)
            || !TryNormalizePath(parent.ExecutablePath, out _)
            || !IsValidParent(process, parent))
        {
            return Effective.Normal;
        }

        if (!visiting.Add(process.ProcessId))
        {
            return Effective.Normal;
        }

        try
        {
            if (visiting.Contains(parent.ProcessId))
            {
                return Effective.Normal;
            }

            var parentEffective = ResolveEffective(parent, visiting);
            if (parentEffective.SourcePath is null
                || parentEffective.SourceMode == ChildInheritanceMode.None
                || !AllowsInheritance(
                    parentEffective.SourceMode,
                    parentEffective.SourcePath,
                    childPath))
            {
                return Effective.Normal;
            }

            return new Effective(
                AppStatus.Unlimited,
                parentEffective.SourcePath,
                parentEffective.SourceMode,
                IsExplicitNormal: false,
                HasExplicitRule: false,
                IsInherited: true);
        }
        finally
        {
            visiting.Remove(process.ProcessId);
        }
    }

    private Effective ClassifyOwn(string? executablePath, string? sha256)
    {
        var hasPath = TryNormalizePath(executablePath, out var normalizedPath);
        string? normalizedHash = null;
        if (!string.IsNullOrWhiteSpace(sha256)
            && Sha256Hash.TryNormalize(sha256, out var hash))
        {
            normalizedHash = hash;
        }

        if (!hasPath && normalizedHash is null)
        {
            return Effective.Normal;
        }

        if (hasPath && _protectedPaths.Contains(normalizedPath))
        {
            return new Effective(
                AppStatus.Unlimited,
                SourcePath: null,
                ChildInheritanceMode.None,
                IsExplicitNormal: false,
                HasExplicitRule: false,
                IsInherited: false);
        }

        var forbidden = false;
        var unlimited = false;
        var explicitNormal = false;
        var mode = ChildInheritanceMode.None;
        foreach (var rule in _rules)
        {
            var matchesPath = hasPath
                              && rule.Path is not null
                              && string.Equals(rule.Path, normalizedPath, StringComparison.Ordinal);
            var matchesHash = normalizedHash is not null
                              && rule.Hash is not null
                              && string.Equals(rule.Hash, normalizedHash, StringComparison.Ordinal);
            if (!matchesPath && !matchesHash)
            {
                continue;
            }

            switch (rule.Status)
            {
                case AppStatus.Forbidden:
                    forbidden = true;
                    break;
                case AppStatus.Unlimited:
                    unlimited = true;
                    if (rule.ChildInheritance > mode)
                    {
                        mode = rule.ChildInheritance;
                    }

                    break;
                case AppStatus.Normal:
                    explicitNormal = true;
                    break;
            }
        }

        if (forbidden)
        {
            return new Effective(
                AppStatus.Forbidden,
                SourcePath: null,
                ChildInheritanceMode.None,
                IsExplicitNormal: false,
                HasExplicitRule: true,
                IsInherited: false);
        }

        if (unlimited)
        {
            var sourceable = hasPath
                             && mode != ChildInheritanceMode.None
                             && !_defaultRulePaths.Contains(normalizedPath);
            return new Effective(
                AppStatus.Unlimited,
                sourceable ? normalizedPath : null,
                sourceable ? mode : ChildInheritanceMode.None,
                IsExplicitNormal: false,
                HasExplicitRule: true,
                IsInherited: false);
        }

        return explicitNormal ? Effective.ExplicitNormal : Effective.Normal;
    }

    private bool IsValidParent(RunningProcess child, RunningProcess parent)
    {
        return parent.ProcessId == child.ParentProcessId
               && child.SessionId == parent.SessionId
               && child.StartTime is { } childStart
               && parent.StartTime is { } parentStart
               && parentStart <= childStart;
    }

    private bool TryNormalizePath(string? rawPath, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        try
        {
            normalized = PathNormalizer.Normalize(rawPath, _systemRoot);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return false;
        }
    }

    private static bool AllowsInheritance(
        ChildInheritanceMode mode,
        string sourcePath,
        string childPath)
    {
        return mode switch
        {
            ChildInheritanceMode.AllDescendants => true,
            ChildInheritanceMode.SameFolder => IsInsideSourceFolder(sourcePath, childPath),
            _ => false,
        };
    }

    private static bool IsInsideSourceFolder(string sourcePath, string childPath)
    {
        var separatorIndex = sourcePath.LastIndexOf('\\');
        if (separatorIndex < 0)
        {
            return false;
        }

        var folderPrefix = sourcePath[..(separatorIndex + 1)];
        return childPath.StartsWith(folderPrefix, StringComparison.Ordinal);
    }

    private static Rule[] NormalizeRules(IEnumerable<AppRule> rules, string systemRoot)
    {
        var normalizedRules = new List<Rule>();
        foreach (var rule in rules)
        {
            if (rule is null)
            {
                throw new ArgumentException("Список правил содержит пустой элемент.", nameof(rules));
            }

            string? path = null;
            if (!string.IsNullOrWhiteSpace(rule.Path))
            {
                path = PathNormalizer.Normalize(rule.Path, systemRoot);
            }

            string? hash = null;
            if (!string.IsNullOrWhiteSpace(rule.Sha256))
            {
                if (!Sha256Hash.TryNormalize(rule.Sha256, out hash))
                {
                    throw new ArgumentException(
                        $"Правило содержит некорректный SHA-256: \"{rule.Sha256}\".",
                        nameof(rules));
                }
            }

            if (path is null && hash is null)
            {
                throw new ArgumentException("Правило должно содержать путь или SHA-256.", nameof(rules));
            }

            if (!Enum.IsDefined(rule.Status))
            {
                throw new ArgumentException(
                    $"Неизвестный статус правила: {(int)rule.Status}.",
                    nameof(rules));
            }

            if (!Enum.IsDefined(rule.ChildInheritance))
            {
                throw new ArgumentException(
                    $"Неизвестный режим наследования правила: {(int)rule.ChildInheritance}.",
                    nameof(rules));
            }

            if (rule.Status != AppStatus.Unlimited
                && rule.ChildInheritance != ChildInheritanceMode.None)
            {
                throw new ArgumentException(
                    "Наследование дочерними процессами допустимо только для безлимитных правил.",
                    nameof(rules));
            }

            normalizedRules.Add(new Rule(path, hash, rule.Status, rule.ChildInheritance));
        }

        return [.. normalizedRules];
    }

    private static HashSet<string> NormalizeProtectedPaths(
        IEnumerable<string>? protectedPaths,
        string systemRoot)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (protectedPaths is null)
        {
            return result;
        }

        foreach (var protectedPath in protectedPaths)
        {
            if (string.IsNullOrWhiteSpace(protectedPath))
            {
                throw new ArgumentException(
                    "Список защищённых путей содержит пустой элемент.",
                    nameof(protectedPaths));
            }

            result.Add(PathNormalizer.Normalize(protectedPath, systemRoot));
        }

        return result;
    }
}
