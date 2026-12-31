namespace TimeGuard.Cli.Formatting;

/// <summary>Тексты общей справки и справки по отдельной команде.</summary>
internal static class HelpFormatter
{
    public static void WriteGeneral(TextWriter writer, IEnumerable<ICliCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(commands);

        writer.WriteLine("TimeGuardCli — управление службой TimeGuard через именованный канал.");
        writer.WriteLine();
        writer.WriteLine("Использование:");
        writer.WriteLine("  TimeGuardCli <команда> [аргументы] [--pin <PIN>]");
        writer.WriteLine("  TimeGuardCli help [команда]");
        writer.WriteLine();
        writer.WriteLine("Команды:");
        var commandList = commands.ToList();
        var usageWidth = commandList.Count == 0
            ? 0
            : commandList.Max(command => command.Usage.Length);
        foreach (var command in commandList)
        {
            writer.WriteLine($"  {command.Usage.PadRight(usageWidth)}  {command.Description}");
        }

        writer.WriteLine();
        writer.WriteLine("Дни недели: monday/mon (пн), tuesday/tue (вт), wednesday/wed (ср),");
        writer.WriteLine("  thursday/thu (чт), friday/fri (пт), saturday/sat (сб), sunday/sun (вс).");
        writer.WriteLine();
        WriteCommonOptions(writer);
    }

    public static void WriteCommand(TextWriter writer, ICliCommand command)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(command);

        writer.WriteLine(command.Description);
        writer.WriteLine();
        writer.WriteLine("Использование:");
        writer.WriteLine($"  TimeGuardCli {command.Usage}");
        writer.WriteLine();
        WriteCommonOptions(writer);
    }

    private static void WriteCommonOptions(TextWriter writer)
    {
        writer.WriteLine("Общие параметры:");
        writer.WriteLine("  --pin <PIN>   PIN для защищённых команд, если вы не администратор");
        writer.WriteLine("  -h, --help    Показать справку по команде");
        writer.WriteLine();
        writer.WriteLine("Коды возврата:");
        writer.WriteLine("  0 — успех");
        writer.WriteLine("  1 — внутренняя ошибка");
        writer.WriteLine("  2 — ошибка аргументов");
        writer.WriteLine("  3 — команда отклонена службой (нет прав, неверный PIN и т. п.)");
        writer.WriteLine("  4 — служба недоступна или ошибка именованного канала");
    }
}
