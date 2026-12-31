using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Configuration;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Меняет дневной лимит одного дня недели.</summary>
public sealed class SetLimitCommandHandler : IIpcCommandHandler
{
    private readonly ISettingsService _settingsService;
    private readonly IIpcStatusProvider _statusProvider;

    public SetLimitCommandHandler(
        ISettingsService settingsService,
        IIpcStatusProvider statusProvider)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(statusProvider);

        _settingsService = settingsService;
        _statusProvider = statusProvider;
    }

    public Type RequestType => typeof(SetLimitRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var setLimit = (SetLimitRequest)request;
        if (!Enum.IsDefined(setLimit.Day))
        {
            throw new ArgumentException($"Неизвестный день недели: {(int)setLimit.Day}.", nameof(request));
        }

        _settingsService.Update(settings => settings.SetLimit(setLimit.Day, setLimit.Minutes));
        return IpcResponse.Ok(_statusProvider.Build());
    }
}
