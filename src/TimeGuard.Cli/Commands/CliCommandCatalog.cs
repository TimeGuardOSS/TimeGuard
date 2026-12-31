namespace TimeGuard.Cli.Commands;

/// <summary>Каталог всех команд CLI в порядке вывода в справке.</summary>
internal static class CliCommandCatalog
{
    public static IReadOnlyList<ICliCommand> CreateDefault() =>
    [
        new StatusCommand(),
        new SetLimitCommand(),
        new SetResetHourCommand(),
        new AddUnlimitedCommand(),
        new AddForbiddenCommand(),
        new RemoveRuleCommand(),
        new GrantExtraTimeCommand(),
        new SetPinCommand(),
        new AgentProbeCommand(),
    ];
}
