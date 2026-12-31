namespace TimeGuard.Cli.Parsing;

/// <summary>
/// Разбор аргументов одной команды: позиционные значения и именованные параметры
/// вида <c>--имя значение</c> или <c>--имя=значение</c>. Неизвестные и повторные
/// параметры отклоняются.
/// </summary>
internal sealed class CommandArguments
{
    private readonly List<string> _positionals;
    private readonly Dictionary<string, string> _options;
    private readonly HashSet<string> _flags;

    private CommandArguments(
        List<string> positionals,
        Dictionary<string, string> options,
        HashSet<string> flags)
    {
        _positionals = positionals;
        _options = options;
        _flags = flags;
    }

    public IReadOnlyList<string> Positionals => _positionals;

    public static CommandArguments Parse(
        IReadOnlyList<string> tokens,
        params string[] allowedOptions) =>
        ParseCore(tokens, allowedOptions, []);

    /// <summary>Разбор с поддержкой булевых флагов без значения (например, <c>--locked</c>).</summary>
    public static CommandArguments ParseWithFlags(
        IReadOnlyList<string> tokens,
        string[] allowedOptions,
        string[] allowedFlags) =>
        ParseCore(tokens, allowedOptions, allowedFlags);

    private static CommandArguments ParseCore(
        IReadOnlyList<string> tokens,
        string[] allowedOptions,
        string[] allowedFlags)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(allowedOptions);
        ArgumentNullException.ThrowIfNull(allowedFlags);

        var allowed = new HashSet<string>(allowedOptions, StringComparer.Ordinal);
        var flagsAllowed = new HashSet<string>(allowedFlags, StringComparer.Ordinal);
        if (allowed.Overlaps(flagsAllowed))
        {
            throw new ArgumentException("Параметр не может быть одновременно опцией и флагом.");
        }

        var positionals = new List<string>();
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                positionals.Add(token);
                continue;
            }

            var equalsIndex = token.IndexOf('=');
            var name = equalsIndex >= 0
                ? token[2..equalsIndex]
                : token[2..];

            if (name.Length == 0)
            {
                throw new CliUsageException($"Неизвестный параметр: «{token}».");
            }

            if (flagsAllowed.Contains(name))
            {
                if (equalsIndex >= 0)
                {
                    throw new CliUsageException($"Параметр --{name} не принимает значение.");
                }

                if (!flags.Add(name))
                {
                    throw new CliUsageException($"Параметр --{name} указан несколько раз.");
                }

                continue;
            }

            if (!allowed.Contains(name))
            {
                throw new CliUsageException($"Неизвестный параметр: «{token}».");
            }

            if (options.ContainsKey(name))
            {
                throw new CliUsageException($"Параметр --{name} указан несколько раз.");
            }

            string value;
            if (equalsIndex >= 0)
            {
                value = token[(equalsIndex + 1)..];
                if (value.Length == 0)
                {
                    throw new CliUsageException($"Параметр --{name} требует значение.");
                }
            }
            else
            {
                if (index + 1 >= tokens.Count
                    || tokens[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new CliUsageException($"Параметр --{name} требует значение.");
                }

                value = tokens[++index];
                if (value.Length == 0)
                {
                    throw new CliUsageException($"Параметр --{name} требует значение.");
                }
            }

            options[name] = value;
        }

        return new CommandArguments(positionals, options, flags);
    }

    public string? GetOption(string name) =>
        _options.TryGetValue(name, out var value) ? value : null;

    public bool HasFlag(string name) => _flags.Contains(name);
}
