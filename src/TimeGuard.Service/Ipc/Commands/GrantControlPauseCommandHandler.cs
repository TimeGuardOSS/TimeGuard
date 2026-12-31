using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Приостанавливает контроль на указанное число минут и возвращает обновлённый статус.</summary>
public sealed class GrantControlPauseCommandHandler : IIpcCommandHandler
{
    private readonly IRuntimeState _runtimeState;
    private readonly IIpcStatusProvider _statusProvider;

    public GrantControlPauseCommandHandler(
        IRuntimeState runtimeState,
        IIpcStatusProvider statusProvider)
    {
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
        _statusProvider = statusProvider ?? throw new ArgumentNullException(nameof(statusProvider));
    }

    public Type RequestType => typeof(GrantControlPauseRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var pause = (GrantControlPauseRequest)request;
        if (pause.Minutes < ControlOverrideRules.MinPauseMinutes
            || pause.Minutes > ControlOverrideRules.MaxPauseHours * 60)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                pause.Minutes,
                $"Пауза контроля должна быть от {ControlOverrideRules.MinPauseMinutes} минуты " +
                $"до {ControlOverrideRules.MaxPauseHours} часов.");
        }

        _runtimeState.GrantControlPause(TimeSpan.FromMinutes(pause.Minutes));
        return IpcResponse.Ok(_statusProvider.Build());
    }
}
