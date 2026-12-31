using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Ipc;

/// <summary>Формирует снимок настроек и текущего учёта для IPC-ответов.</summary>
public interface IIpcStatusProvider
{
    IpcStatusSnapshot Build();

    /// <summary>
    /// Облегчённый снимок только текущего учёта и порогов предупреждений для
    /// периодического опроса агентом: без полных настроек, правил и расхода по приложениям.
    /// </summary>
    IpcStatusSummarySnapshot BuildSummary();
}
