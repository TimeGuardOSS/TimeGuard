using TimeGuard.Core;

namespace TimeGuard.Cli.Commands;

/// <summary>Добавляет безлимитное приложение или правило по SHA-256.</summary>
internal sealed class AddUnlimitedCommand : AddRuleCommand
{
    public AddUnlimitedCommand()
        : base(AppStatus.Unlimited, "безлимит")
    {
    }

    public override string Name => "add-unlimited";

    public override string Usage => "add-unlimited <путь> [--sha256 <хеш>]";

    public override string Description => "Добавить безлимитное приложение (или правило по SHA-256).";
}
