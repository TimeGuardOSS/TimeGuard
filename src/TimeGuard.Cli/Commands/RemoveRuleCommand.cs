using TimeGuard.Cli.Parsing;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Commands;

/// <summary>Удаляет правило приложения по пути и/или SHA-256 (с дополнительным фильтром статуса).</summary>
internal sealed class RemoveRuleCommand : ICliCommand
{
    private static readonly Dictionary<string, AppStatus> Statuses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["normal"] = AppStatus.Normal,
        ["обычное"] = AppStatus.Normal,
        ["обычный"] = AppStatus.Normal,
        ["unlimited"] = AppStatus.Unlimited,
        ["безлимит"] = AppStatus.Unlimited,
        ["безлимитное"] = AppStatus.Unlimited,
        ["forbidden"] = AppStatus.Forbidden,
        ["запрет"] = AppStatus.Forbidden,
        ["запрещённое"] = AppStatus.Forbidden,
        ["запрещенное"] = AppStatus.Forbidden,
    };

    public string Name => "remove-rule";

    public string Usage => "remove-rule [путь] [--sha256 <хеш>] [--status <статус>]";

    public string Description => "Удалить правило по пути и/или SHA-256 (нужен хотя бы один критерий).";

    public Task<int> ExecuteAsync(IReadOnlyList<string> args, CliContext context)
    {
        var parsed = CommandArguments.Parse(args, "sha256", "status");
        if (parsed.Positionals.Count > 1)
        {
            throw new CliUsageException("Укажите не более одного пути приложения.");
        }

        var path = parsed.Positionals.Count == 1 ? parsed.Positionals[0] : null;
        var sha256 = parsed.GetOption("sha256");
        var statusText = parsed.GetOption("status");

        if (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(sha256))
        {
            throw new CliUsageException("Укажите путь приложения и/или параметр --sha256.");
        }

        if (sha256 is not null && !Sha256Hash.TryNormalize(sha256, out _))
        {
            throw new CliUsageException(
                $"Некорректный SHA-256: «{sha256}». Ожидается {Sha256Hash.HexLength} шестнадцатеричных символов.");
        }

        AppStatus? status = null;
        if (statusText is not null)
        {
            if (!Statuses.TryGetValue(statusText.Trim(), out var parsedStatus))
            {
                throw new CliUsageException(
                    $"Неизвестный статус правила: «{statusText}». Используйте normal, unlimited или forbidden.");
            }

            status = parsedStatus;
        }

        var request = new RemoveRuleRequest
        {
            Path = string.IsNullOrWhiteSpace(path) ? null : path,
            Sha256 = sha256,
            Status = status,
            Pin = context.Pin,
        };
        return context.SendAsync(request, "Правило удалено.");
    }
}
