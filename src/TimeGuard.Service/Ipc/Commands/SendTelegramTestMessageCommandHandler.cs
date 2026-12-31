using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Отправляет тестовое сообщение в привязанный родительский чат Telegram и
/// возвращает актуальный снимок настроек. Сетевой вызов выполняет служба через
/// <see cref="TelegramTestMessageService"/>; токен в ответ и ошибки не попадает.
/// </summary>
public sealed class SendTelegramTestMessageCommandHandler : IIpcCommandHandler
{
    private readonly TelegramTestMessageService _testMessageService;
    private readonly ITelegramBotService _telegramBotService;

    public SendTelegramTestMessageCommandHandler(
        TelegramTestMessageService testMessageService,
        ITelegramBotService telegramBotService)
    {
        _testMessageService = testMessageService
                              ?? throw new ArgumentNullException(nameof(testMessageService));
        _telegramBotService = telegramBotService
                              ?? throw new ArgumentNullException(nameof(telegramBotService));
    }

    public Type RequestType => typeof(SendTelegramTestMessageRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);

        try
        {
            _testMessageService.SendAsync().ConfigureAwait(false).GetAwaiter().GetResult();
            return IpcResponse.OkTelegramSettings(_telegramBotService.GetSnapshot());
        }
        catch (InvalidOperationException ex)
        {
            return IpcResponse.Error(IpcErrorCodes.InvalidRequest, ex.Message);
        }
        catch (TelegramBotApiException ex)
        {
            return IpcResponse.Error(IpcErrorCodes.TelegramUnavailable, ex.Message);
        }
    }
}
