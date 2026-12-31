using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Сохраняет настройки проактивных уведомлений Telegram и возвращает снимок.</summary>
public sealed class SetTelegramNotificationSettingsCommandHandler : IIpcCommandHandler
{
    private readonly ITelegramBotService _telegramBotService;

    public SetTelegramNotificationSettingsCommandHandler(ITelegramBotService telegramBotService)
    {
        ArgumentNullException.ThrowIfNull(telegramBotService);
        _telegramBotService = telegramBotService;
    }

    public Type RequestType => typeof(SetTelegramNotificationSettingsRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);

        var settings = (SetTelegramNotificationSettingsRequest)request;
        if (settings.NotificationThresholdMinutes is null)
        {
            throw new ArgumentException("Список порогов уведомлений обязателен.", nameof(request));
        }

        _telegramBotService.UpdateNotificationSettings(new TelegramNotificationSettings(
            settings.NotifyThresholds,
            [.. settings.NotificationThresholdMinutes],
            settings.NotifyLimitExhausted,
            settings.NotifyDailySummary,
            settings.DailySummaryHour,
            settings.DailySummaryMinute,
            settings.NotifyForbiddenLaunch));
        return IpcResponse.OkTelegramSettings(_telegramBotService.GetSnapshot());
    }
}
