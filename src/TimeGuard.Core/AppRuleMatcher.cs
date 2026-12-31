namespace TimeGuard.Core;

/// <summary>
/// Определяет статус приложения по правилам. Пути сравниваются после нормализации без учёта
/// регистра; SHA-256 сравнивается без учёта регистра hex-строки. Приоритет статусов:
/// запрещено &gt; безлимит &gt; обычное. Защищённые служебные пути TimeGuard всегда
/// безлимитны и не могут быть запрещены настройками. Неизвестные приложения считаются обычными.
/// </summary>
public sealed class AppRuleMatcher
{
    private readonly Rule[] _rules;
    private readonly AppRule[] _resolverRules;
    private readonly string _systemRoot;
    private readonly HashSet<string> _protectedPaths;

    private readonly record struct Rule(string? Path, string? Hash, AppStatus Status);

    public AppRuleMatcher(
        IEnumerable<AppRule> rules,
        string systemRoot = TimeGuardSettings.DefaultSystemRoot,
        IEnumerable<string>? protectedPaths = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (string.IsNullOrWhiteSpace(systemRoot))
        {
            throw new ArgumentException("SystemRoot не может быть пустым.", nameof(systemRoot));
        }

        _systemRoot = systemRoot;
        _protectedPaths = new HashSet<string>(StringComparer.Ordinal);
        if (protectedPaths is not null)
        {
            foreach (var protectedPath in protectedPaths)
            {
                if (string.IsNullOrWhiteSpace(protectedPath))
                {
                    throw new ArgumentException(
                        "Список защищённых путей содержит пустой элемент.",
                        nameof(protectedPaths));
                }

                _protectedPaths.Add(PathNormalizer.Normalize(protectedPath, systemRoot));
            }
        }

        var normalizedRules = new List<Rule>();
        var resolverRules = new List<AppRule>();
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
                        $"Правило содержит некорректный SHA-256: \"{rule.Sha256}\".", nameof(rules));
                }
            }

            if (path is null && hash is null)
            {
                throw new ArgumentException("Правило должно содержать путь или SHA-256.", nameof(rules));
            }

            if (!Enum.IsDefined(rule.Status))
            {
                throw new ArgumentException($"Неизвестный статус правила: {(int)rule.Status}.", nameof(rules));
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

            normalizedRules.Add(new Rule(path, hash, rule.Status));
            resolverRules.Add(new AppRule
            {
                Path = path,
                Sha256 = hash,
                Status = rule.Status,
                ChildInheritance = rule.ChildInheritance,
            });
        }

        _rules = [.. normalizedRules];
        _resolverRules = [.. resolverRules];
    }

    /// <summary>
    /// Создаёт резолвер эффективных статусов для процессов снимка по тем же правилам
    /// и защищённым путям.
    /// </summary>
    public ProcessStatusResolver CreateResolver(IEnumerable<RunningProcess> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);
        return new ProcessStatusResolver(_resolverRules, processes, _systemRoot, _protectedPaths);
    }

    /// <summary>Возвращает итоговый статус приложения по его пути и (при наличии) SHA-256.</summary>
    public AppStatus Classify(string? appPath, string? sha256 = null)
    {
        string? normalizedPath = null;
        if (!string.IsNullOrWhiteSpace(appPath))
        {
            normalizedPath = PathNormalizer.Normalize(appPath, _systemRoot);
        }

        string? normalizedHash = null;
        if (Sha256Hash.TryNormalize(sha256, out var hash))
        {
            normalizedHash = hash;
        }

        if (normalizedPath is null && normalizedHash is null)
        {
            return AppStatus.Normal;
        }

        if (normalizedPath is not null && _protectedPaths.Contains(normalizedPath))
        {
            return AppStatus.Unlimited;
        }

        var unlimited = false;
        foreach (var rule in _rules)
        {
            var matchesPath = rule.Path is not null
                              && normalizedPath is not null
                              && string.Equals(rule.Path, normalizedPath, StringComparison.Ordinal);
            var matchesHash = rule.Hash is not null
                              && normalizedHash is not null
                              && string.Equals(rule.Hash, normalizedHash, StringComparison.Ordinal);

            if (!matchesPath && !matchesHash)
            {
                continue;
            }

            if (rule.Status == AppStatus.Forbidden)
            {
                // Запрет имеет наивысший приоритет — дальше искать нет смысла.
                return AppStatus.Forbidden;
            }

            if (rule.Status == AppStatus.Unlimited)
            {
                unlimited = true;
            }
        }

        return unlimited ? AppStatus.Unlimited : AppStatus.Normal;
    }
}
