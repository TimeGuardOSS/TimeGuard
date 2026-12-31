using TimeGuard.Core;

namespace TimeGuard.Cli.Commands;

/// <summary>Добавляет запрещённое приложение или правило по SHA-256.</summary>
internal sealed class AddForbiddenCommand : AddRuleCommand
{
    public AddForbiddenCommand()
        : base(AppStatus.Forbidden, "запрет")
    {
    }

    public override string Name => "add-forbidden";

    public override string Usage => "add-forbidden <путь> [--sha256 <хеш>]";

    public override string Description => "Добавить запрещённое приложение (или правило по SHA-256).";
}
