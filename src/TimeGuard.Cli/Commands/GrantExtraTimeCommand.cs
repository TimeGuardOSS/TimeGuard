using TimeGuard.Cli.Parsing;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Commands;

/// <summary>Начисляет дополнительное время на текущий логический день (по умолчанию 15 минут).</summary>
internal sealed class GrantExtraTimeCommand : ICliCommand
{
    private const int MaxMinutes = 24 * 60;

    public string Name => "grant-extra-time";

    public string Usage => "grant-extra-time [минуты]";

    public string Description => "Начислить дополнительное время на сегодня (по умолчанию 15 минут).";

    public Task<int> ExecuteAsync(IReadOnlyList<string> args, CliContext context)
    {
        var parsed = CommandArguments.Parse(args);
        if (parsed.Positionals.Count > 1)
        {
            throw new CliUsageException("Укажите не более одного количества минут.");
        }

        var minutes = parsed.Positionals.Count == 0
            ? GrantExtraTimeRequest.DefaultMinutes
            : IntegerArgumentParser.Parse(
                parsed.Positionals[0],
                "количество минут",
                1,
                MaxMinutes);

        var request = new GrantExtraTimeRequest
        {
            Minutes = minutes,
            Pin = context.Pin,
        };
        return context.SendAsync(request, $"Начислено дополнительное время: {minutes} мин.");
    }
}
