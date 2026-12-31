using TimeGuard.Cli.Parsing;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Commands;

/// <summary>Устанавливает час сброса логического дня.</summary>
internal sealed class SetResetHourCommand : ICliCommand
{
    public string Name => "set-reset-hour";

    public string Usage => "set-reset-hour <час>";

    public string Description => "Установить час сброса логического дня (0–23).";

    public Task<int> ExecuteAsync(IReadOnlyList<string> args, CliContext context)
    {
        var parsed = CommandArguments.Parse(args);
        if (parsed.Positionals.Count != 1)
        {
            throw new CliUsageException("Укажите час сброса от 0 до 23.");
        }

        var hour = IntegerArgumentParser.Parse(
            parsed.Positionals[0],
            "час сброса",
            0,
            23);

        var request = new SetResetHourRequest
        {
            ResetHour = hour,
            Pin = context.Pin,
        };
        return context.SendAsync(request, "Час сброса сохранён.");
    }
}
