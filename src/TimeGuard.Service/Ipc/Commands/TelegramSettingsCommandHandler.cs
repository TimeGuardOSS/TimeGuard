using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Возвращает безопасный снимок настроек Telegram без токена и chat id.</summary>
public sealed class TelegramSettingsCommandHandler : IIpcCommandHandler
{
    private readonly ITelegramBotService _telegramBotService;

    public TelegramSettingsCommandHandler(ITelegramBotService telegramBotService)
    {
        ArgumentNullException.ThrowIfNull(telegramBotService);
        _telegramBotService = telegramBotService;
    }

    public Type RequestType => typeof(TelegramSettingsRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        return IpcResponse.OkTelegramSettings(_telegramBotService.GetSnapshot());
    }
}
