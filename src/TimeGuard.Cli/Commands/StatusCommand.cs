using TimeGuard.Cli.Parsing;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Commands;

/// <summary>Показывает текущий статус, лимиты и правила службы.</summary>
internal sealed class StatusCommand : ICliCommand
{
    public string Name => "status";

    public string Usage => "status";

    public string Description => "Показать текущий статус, лимиты и правила.";

    public Task<int> ExecuteAsync(IReadOnlyList<string> args, CliContext context)
    {
        var parsed = CommandArguments.Parse(args);
        if (parsed.Positionals.Count != 0)
        {
            throw new CliUsageException("Команда status не принимает дополнительных аргументов.");
        }

        return context.SendAsync(new StatusRequest());
    }
}
