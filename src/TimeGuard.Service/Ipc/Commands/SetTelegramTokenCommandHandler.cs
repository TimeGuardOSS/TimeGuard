using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Сохраняет токен Telegram-бота и сразу возвращает снимок со статусом проверки.
/// Сетевой вызов getMe выполняет фоновая служба, поэтому IPC-обработчик не блокируется.
/// </summary>
public sealed class SetTelegramTokenCommandHandler : IIpcCommandHandler
{
    private readonly ITelegramBotService _telegramBotService;

    public SetTelegramTokenCommandHandler(ITelegramBotService telegramBotService)
    {
        ArgumentNullException.ThrowIfNull(telegramBotService);
        _telegramBotService = telegramBotService;
    }

    public Type RequestType => typeof(SetTelegramTokenRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var setToken = (SetTelegramTokenRequest)request;
        _telegramBotService.SetToken(setToken.Token);
        return IpcResponse.OkTelegramSettings(_telegramBotService.GetSnapshot());
    }
}
