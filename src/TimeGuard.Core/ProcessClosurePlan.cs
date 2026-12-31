namespace TimeGuard.Core;

/// <summary>
/// План закрытия дерева процессов: корневые процессы из плана принуждения и их потомки
/// в той же сессии, за исключением безлимитных приложений и процессов без известного пути.
/// </summary>
public sealed record ProcessClosurePlan
{
    public ProcessClosurePlan(IReadOnlyList<RunningProcess> processes)
    {
        Processes = processes ?? throw new ArgumentNullException(nameof(processes));
        ProcessIds = Processes.Select(process => process.ProcessId).ToArray();
    }

    public IReadOnlyList<RunningProcess> Processes { get; }

    public IReadOnlyList<int> ProcessIds { get; }

    public bool IsEmpty => Processes.Count == 0;
}
