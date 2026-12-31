using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Создаёт одноразовый код привязки родительского чата на 10 минут.</summary>
public sealed class CreateTelegramPairingCodeCommandHandler : IIpcCommandHandler
{
    private readonly ITelegramBotService _telegramBotService;

    public CreateTelegramPairingCodeCommandHandler(ITelegramBotService telegramBotService)
    {
        ArgumentNullException.ThrowIfNull(telegramBotService);
        _telegramBotService = telegramBotService;
    }

    public Type RequestType => typeof(CreateTelegramPairingCodeRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);

        try
        {
            var role = ((CreateTelegramPairingCodeRequest)request).Role;
            return IpcResponse.OkTelegramSettings(_telegramBotService.CreatePairingCode(role));
        }
        catch (InvalidOperationException ex)
        {
            return IpcResponse.Error(IpcErrorCodes.InvalidRequest, ex.Message);
        }
    }
}
