using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Заявки ребёнка на дополнительное время: создание, удалённое одобрение через
/// Telegram, истечение срока и отмена при локальной выдаче времени. Сетевые вызовы
/// Telegram выполняются только этим сервисом и фоновыми worker-ами.
/// </summary>
public interface IExtraTimeRequestService
{
    /// <summary>
    /// Создаёт заявку и отправляет сообщение с кнопками в привязанный чат. Повторный
    /// запрос пользователя возвращает уже активную заявку без нового сообщения.
    /// </summary>
    IpcExtraTimeRequestSnapshot CreateRequest(string requesterSid, string? requesterName, int minutes);

    /// <summary>Возвращает статус заявки с учётом истечения срока или null, если её нет.</summary>
    ExtraTimeRequestStatusView? GetRequestStatus(string requestId);

    /// <summary>
    /// Отменяет ожидающую заявку создателем, обновляет карточку в Telegram и возвращает
    /// её снимок. Для уже обработанной или чужой заявки выбрасывает InvalidOperationException.
    /// </summary>
    IpcExtraTimeRequestSnapshot CancelRequest(string requestId, string requesterSid);

    /// <summary>Обрабатывает нажатие inline-кнопки «Одобрить» или «Отклонить».</summary>
    Task HandleCallbackAsync(
        string token,
        TelegramCallbackQuery callbackQuery,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Обрабатывает текстовое сообщение в привязанном чате как количество минут после
    /// нажатия «Другое». Возвращает true, если сообщение обработано как ответ.
    /// </summary>
    Task<bool> HandleCustomMinutesMessageAsync(
        string token,
        TelegramMessage message,
        CancellationToken cancellationToken = default);

    /// <summary>Помечает истёкшие ожидающие заявки и редактирует их сообщения.</summary>
    Task<int> ExpirePendingRequestsAsync(CancellationToken cancellationToken = default);

    /// <summary>Удаляет старые завершённые заявки, срок хранения которых истёк.</summary>
    int PruneOldRequests();

    /// <summary>Полный цикл фоновой очистки: истечение срока и удаление старых заявок.</summary>
    Task RunMaintenanceAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Отменяет активные ожидающие заявки перед локальной выдачей времени (PIN,
    /// администратор, CLI), чтобы родитель не одобрил лишнее. Возвращает число отменённых.
    /// </summary>
    int CancelActiveRequestsForLocalGrant();
}
