using TimeGuard.Cli.Parsing;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Commands;

/// <summary>
/// Общая реализация команд add-unlimited и add-forbidden: путь приложения и/или SHA-256.
/// </summary>
internal abstract class AddRuleCommand : ICliCommand
{
    private readonly AppStatus _status;
    private readonly string _statusLabel;

    protected AddRuleCommand(AppStatus status, string statusLabel)
    {
        _status = status;
        _statusLabel = statusLabel;
    }

    public abstract string Name { get; }

    public abstract string Usage { get; }

    public abstract string Description { get; }

    public Task<int> ExecuteAsync(IReadOnlyList<string> args, CliContext context)
    {
        var parsed = CommandArguments.Parse(args, "sha256");
        if (parsed.Positionals.Count > 1)
        {
            throw new CliUsageException("Укажите не более одного пути приложения.");
        }

        var path = parsed.Positionals.Count == 1 ? parsed.Positionals[0] : null;
        var sha256 = parsed.GetOption("sha256");

        if (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(sha256))
        {
            throw new CliUsageException("Укажите путь приложения и/или параметр --sha256.");
        }

        if (sha256 is not null && !Sha256Hash.TryNormalize(sha256, out _))
        {
            throw new CliUsageException(
                $"Некорректный SHA-256: «{sha256}». Ожидается {Sha256Hash.HexLength} шестнадцатеричных символов.");
        }

        var request = new AddRuleRequest
        {
            Path = string.IsNullOrWhiteSpace(path) ? null : path,
            Sha256 = sha256,
            Status = _status,
            Pin = context.Pin,
        };
        return context.SendAsync(request, $"Правило «{_statusLabel}» сохранено.");
    }
}
