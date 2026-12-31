using TimeGuard.Cli.Parsing;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Commands;

/// <summary>Устанавливает PIN при первом запуске или меняет существующий (только администратор).</summary>
internal sealed class SetPinCommand : ICliCommand
{
    public string Name => "set-pin";

    public string Usage => "set-pin <новый PIN> [--current <текущий PIN>]";

    public string Description => "Установить PIN (первый раз) или сменить существующий.";

    public Task<int> ExecuteAsync(IReadOnlyList<string> args, CliContext context)
    {
        if (context.Pin is not null)
        {
            throw new CliUsageException(
                "Для смены PIN используйте --current <текущий PIN>, а не --pin.");
        }

        var parsed = CommandArguments.Parse(args, "current");
        if (parsed.Positionals.Count != 1 || string.IsNullOrEmpty(parsed.Positionals[0]))
        {
            throw new CliUsageException("Укажите новый PIN.");
        }

        var newPin = parsed.Positionals[0];
        var currentPin = parsed.GetOption("current");
        var request = new SetPinRequest
        {
            NewPin = newPin,
            CurrentPin = currentPin,
        };
        var successMessage = currentPin is null ? "PIN установлен." : "PIN изменён.";
        return context.SendAsync(request, successMessage);
    }
}
