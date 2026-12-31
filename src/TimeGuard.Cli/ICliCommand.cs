using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli;

internal interface ICliCommand
{
    string Name { get; }

    /// <summary>Краткая строка использования без имени исполняемого файла.</summary>
    string Usage { get; }

    string Description { get; }

    Task<int> ExecuteAsync(IReadOnlyList<string> args, CliContext context);
}
