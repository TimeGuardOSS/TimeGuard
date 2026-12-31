using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Удаляет токен Telegram-бота, сбрасывает привязку чата и отменяет заявки.</summary>
public sealed class RemoveTelegramTokenCommandHandler : IIpcCommandHandler
{
    private readonly ITelegramBotService _telegramBotService;

    public RemoveTelegramTokenCommandHandler(ITelegramBotService telegramBotService)
    {
        ArgumentNullException.ThrowIfNull(telegramBotService);
        _telegramBotService = telegramBotService;
    }

    public Type RequestType => typeof(RemoveTelegramTokenRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        _telegramBotService.RemoveToken();
        return IpcResponse.OkTelegramSettings(_telegramBotService.GetSnapshot());
    }
}
