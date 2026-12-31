using TimeGuard.Cli.Parsing;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Commands;

/// <summary>Устанавливает дневной лимит для одного дня недели.</summary>
internal sealed class SetLimitCommand : ICliCommand
{
    public string Name => "set-limit";

    public string Usage => "set-limit <день> <минуты>";

    public string Description => "Установить дневной лимит (0–1440 минут).";

    public Task<int> ExecuteAsync(IReadOnlyList<string> args, CliContext context)
    {
        var parsed = CommandArguments.Parse(args);
        if (parsed.Positionals.Count != 2)
        {
            throw new CliUsageException("Укажите день недели и лимит в минутах.");
        }

        var day = DayArgumentParser.Parse(parsed.Positionals[0]);
        var minutes = IntegerArgumentParser.Parse(
            parsed.Positionals[1],
            "лимит в минутах",
            0,
            TimeGuardSettings.MaxDailyLimitMinutes);

        var request = new SetLimitRequest
        {
            Day = day,
            Minutes = minutes,
            Pin = context.Pin,
        };
        return context.SendAsync(request, "Лимит сохранён.");
    }
}
