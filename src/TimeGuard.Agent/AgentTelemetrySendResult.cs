using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent;

/// <summary>
/// Результат одной попытки отправки телеметрии. При пропуске по интервалу
/// <see cref="Attempted"/> равно false; ошибка транспорта сохраняется в <see cref="Error"/>.
/// </summary>
public sealed record AgentTelemetrySendResult(
    bool Attempted,
    IpcResponse? Response,
    Exception? Error)
{
    public bool Succeeded => Response is { Success: true } && Error is null;
}
