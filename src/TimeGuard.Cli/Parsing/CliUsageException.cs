namespace TimeGuard.Cli.Parsing;

/// <summary>Ошибка аргументов командной строки (неверное число аргументов, параметр или значение).</summary>
internal sealed class CliUsageException : Exception
{
    public CliUsageException(string message)
        : base(message)
    {
    }
}
