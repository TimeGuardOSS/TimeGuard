namespace TimeGuard.Cli.Parsing;

/// <summary>Извлечение общего параметра <c>--pin</c> из аргументов любой команды.</summary>
internal static class GlobalOptions
{
    public static (string? Pin, IReadOnlyList<string> Remaining) ExtractPin(
        IReadOnlyList<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        string? pin = null;
        var remaining = new List<string>(tokens.Count);

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token == "--pin" || token.StartsWith("--pin=", StringComparison.Ordinal))
            {
                if (pin is not null)
                {
                    throw new CliUsageException("Параметр --pin указан несколько раз.");
                }

                string value;
                if (token.StartsWith("--pin=", StringComparison.Ordinal))
                {
                    value = token["--pin=".Length..];
                    if (value.Length == 0)
                    {
                        throw new CliUsageException("Параметр --pin требует значение.");
                    }
                }
                else
                {
                    if (index + 1 >= tokens.Count
                        || tokens[index + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new CliUsageException("Параметр --pin требует значение.");
                    }

                    value = tokens[++index];
                    if (value.Length == 0)
                    {
                        throw new CliUsageException("Параметр --pin требует значение.");
                    }
                }

                pin = value;
                continue;
            }

            remaining.Add(token);
        }

        return (pin, remaining);
    }
}
