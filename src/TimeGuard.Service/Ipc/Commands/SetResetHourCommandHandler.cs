using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Configuration;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Меняет час сброса логического дня.</summary>
public sealed class SetResetHourCommandHandler : IIpcCommandHandler
{
    private readonly ISettingsService _settingsService;
    private readonly IIpcStatusProvider _statusProvider;

    public SetResetHourCommandHandler(
        ISettingsService settingsService,
        IIpcStatusProvider statusProvider)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(statusProvider);

        _settingsService = settingsService;
        _statusProvider = statusProvider;
    }

    public Type RequestType => typeof(SetResetHourRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var setResetHour = (SetResetHourRequest)request;
        _settingsService.Update(settings => settings.ResetHour = setResetHour.ResetHour);
        return IpcResponse.Ok(_statusProvider.Build());
    }
}
