using TimeGuard.Cli.Commands;
using TimeGuard.Cli.Formatting;
using TimeGuard.Cli.Ipc;
using TimeGuard.Cli.Parsing;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli;

/// <summary>
/// Разбор командной строки и диспетчеризация команд. Общие параметры (--pin, справка)
/// обрабатываются здесь, конкретные аргументы — в каждой команде.
/// </summary>
public sealed class CliApplication
{
    private readonly IIpcClient _client;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly Dictionary<string, ICliCommand> _commands;

    public CliApplication(IIpcClient client, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        _client = client;
        _output = output;
        _error = error;
        _commands = new Dictionary<string, ICliCommand>(StringComparer.OrdinalIgnoreCase);
        foreach (var command in CliCommandCatalog.CreateDefault())
        {
            if (!_commands.TryAdd(command.Name, command))
            {
                throw new InvalidOperationException($"Команда «{command.Name}» зарегистрирована несколько раз.");
            }
        }
    }

    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);

        ICliCommand? currentCommand = null;
        try
        {
            if (args.Length == 0)
            {
                _error.WriteLine("Не указана команда.");
                HelpFormatter.WriteGeneral(_error, _commands.Values);
                return CliExitCodes.UsageError;
            }

            if (IsHelpToken(args[0]) || "help".Equals(args[0], StringComparison.OrdinalIgnoreCase))
            {
                return ShowHelp(args);
            }

            if (!_commands.TryGetValue(args[0], out currentCommand))
            {
                _error.WriteLine($"Неизвестная команда: «{args[0]}».");
                _error.WriteLine("Список команд: TimeGuardCli help");
                return CliExitCodes.UsageError;
            }

            var tokens = args.Skip(1).ToList();
            if (tokens.Any(IsHelpToken))
            {
                HelpFormatter.WriteCommand(_output, currentCommand);
                return CliExitCodes.Success;
            }

            var (pin, remaining) = GlobalOptions.ExtractPin(tokens);
            var context = new CliContext(
                _client,
                _output,
                _error,
                pin,
                cancellationToken);
            return await currentCommand.ExecuteAsync(remaining, context).ConfigureAwait(false);
        }
        catch (CliUsageException ex)
        {
            _error.WriteLine($"Ошибка: {ex.Message}");
            if (currentCommand is not null)
            {
                _error.WriteLine($"Использование: TimeGuardCli {currentCommand.Usage}");
                _error.WriteLine($"Справка: TimeGuardCli help {currentCommand.Name}");
            }
            else
            {
                _error.WriteLine("Справка: TimeGuardCli help");
            }

            return CliExitCodes.UsageError;
        }
        catch (Exception ex)
        {
            _error.WriteLine($"Внутренняя ошибка TimeGuardCli: {ex.Message}");
            return CliExitCodes.InternalError;
        }
    }

    private int ShowHelp(string[] args)
    {
        if (args.Length == 1 || IsHelpToken(args[0]))
        {
            if (args.Length > 1)
            {
                throw new CliUsageException("Используйте: TimeGuardCli help [команда].");
            }

            HelpFormatter.WriteGeneral(_output, _commands.Values);
            return CliExitCodes.Success;
        }

        if (args.Length != 2)
        {
            throw new CliUsageException("Используйте: TimeGuardCli help [команда].");
        }

        if (!_commands.TryGetValue(args[1], out var command))
        {
            throw new CliUsageException($"Неизвестная команда: «{args[1]}».");
        }

        HelpFormatter.WriteCommand(_output, command);
        return CliExitCodes.Success;
    }

    private static bool IsHelpToken(string token) =>
        token is "--help" or "-h";
}
