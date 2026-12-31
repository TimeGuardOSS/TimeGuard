using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Configuration;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Задает пороги предупреждений об остатке лимита в минутах (строго по убыванию;
/// пустой список отключает предупреждения). Проверка значений — в настройках.
/// </summary>
public sealed class SetWarningThresholdsCommandHandler : IIpcCommandHandler
{
    private readonly ISettingsService _settingsService;
    private readonly IIpcStatusProvider _statusProvider;

    public SetWarningThresholdsCommandHandler(
        ISettingsService settingsService,
        IIpcStatusProvider statusProvider)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _statusProvider = statusProvider ?? throw new ArgumentNullException(nameof(statusProvider));
    }

    public Type RequestType => typeof(SetWarningThresholdsRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        var setThresholds = (SetWarningThresholdsRequest)request;
        if (setThresholds.Minutes is null)
        {
            throw new ArgumentException("Список порогов предупреждений обязателен.", nameof(request));
        }

        var minutes = setThresholds.Minutes.ToList();
        _settingsService.Update(settings => settings.WarningThresholdMinutes = [.. minutes]);
        return IpcResponse.Ok(_statusProvider.Build());
    }
}
