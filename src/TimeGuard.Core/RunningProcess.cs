namespace TimeGuard.Core;

/// <summary>
/// Снимок запущенного процесса, полученный слоем мониторинга. Путь может отсутствовать,
/// если ОС не позволила его получить; такие процессы не учитываются и не закрываются.
/// </summary>
public sealed record RunningProcess(
    int ProcessId,
    int ParentProcessId,
    int SessionId,
    string? ExecutablePath,
    DateTimeOffset? StartTime = null,
    string? Sha256 = null,
    string? Owner = null);
