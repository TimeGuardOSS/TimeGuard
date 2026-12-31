using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Отвязывает родительский чат и отменяет активные заявки на дополнительное время.</summary>
public sealed class UnlinkTelegramChatCommandHandler : IIpcCommandHandler
{
    private readonly ITelegramBotService _telegramBotService;

    public UnlinkTelegramChatCommandHandler(ITelegramBotService telegramBotService)
    {
        ArgumentNullException.ThrowIfNull(telegramBotService);
        _telegramBotService = telegramBotService;
    }

    public Type RequestType => typeof(UnlinkTelegramChatRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        _telegramBotService.UnlinkChat(((UnlinkTelegramChatRequest)request).LinkId);
        return IpcResponse.OkTelegramSettings(_telegramBotService.GetSnapshot());
    }
}
