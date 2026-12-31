using TimeGuard.Cli.Parsing;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Commands;

/// <summary>
/// Тестовый зонд агента для фазы 3: отправляет телеметрию (приложение на переднем плане
/// и признак блокировки экрана) без PIN. Сессию отправителя служба определяет сама.
/// В фазе 4 заменяется полноценным WPF-агентом.
/// </summary>
internal sealed class AgentProbeCommand : ICliCommand
{
    public string Name => "agent-probe";

    public string Usage => "agent-probe [путь] [--sha256 <хеш>] [--locked]";

    public string Description => "Тестовый зонд: отправить телеметрию агента (без PIN).";

    public Task<int> ExecuteAsync(IReadOnlyList<string> args, CliContext context)
    {
        var parsed = CommandArguments.ParseWithFlags(args, ["sha256"], ["locked"]);
        if (parsed.Positionals.Count > 1)
        {
            throw new CliUsageException("Укажите не более одного пути приложения на переднем плане.");
        }

        var path = parsed.Positionals.Count == 1 ? parsed.Positionals[0] : null;
        var sha256 = parsed.GetOption("sha256");
        string? normalizedHash = null;
        if (sha256 is not null && !Sha256Hash.TryNormalize(sha256, out normalizedHash))
        {
            throw new CliUsageException(
                $"Некорректный SHA-256: «{sha256}». Ожидается {Sha256Hash.HexLength} шестнадцатеричных символов.");
        }

        var request = new AgentTelemetryRequest
        {
            ForegroundPath = string.IsNullOrWhiteSpace(path) ? null : path,
            ForegroundSha256 = normalizedHash,
            ScreenLocked = parsed.HasFlag("locked"),
        };
        return context.SendAcceptedAsync(request, "Телеметрия агента отправлена.");
    }
}
