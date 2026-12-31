using TimeGuard.Core;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Сохраняемая запись заявки: доменные данные заявки и идентификаторы сообщений
/// в чатах Telegram, чтобы после перезапуска службы можно было отредактировать карточки.
/// </summary>
public sealed class ExtraTimeRequestEntry
{
    public ExtraTimeRequest Request { get; set; } = new();

    /// <summary>
    /// Идентификатор первого сообщения с кнопками (совместимость со старым файлом);
    /// новые заявки дополнительно хранят все карточки в <see cref="TelegramMessages"/>.
    /// </summary>
    public long? TelegramMessageId { get; set; }

    /// <summary>Карточки заявки во всех чатах, куда она отправлялась.</summary>
    public List<ExtraTimeRequestMessage> TelegramMessages { get; set; } = [];

    /// <summary>Имя ребёнка из запроса для сохранения контекста карточки после решения.</summary>
    public string? RequesterName { get; set; }

    public ExtraTimeRequestEntry Clone()
    {
        return new ExtraTimeRequestEntry
        {
            Request = Request is null ? new ExtraTimeRequest() : Request.Clone(),
            TelegramMessageId = TelegramMessageId,
            TelegramMessages = TelegramMessages is null
                ? []
                : TelegramMessages
                    .Select(message => message is null ? null! : message.Clone())
                    .ToList(),
            RequesterName = RequesterName,
        };
    }

    public void Validate()
    {
        if (Request is null)
        {
            throw new InvalidDataException("Запись заявки на дополнительное время не содержит самой заявки.");
        }

        Request.Validate();

        if (TelegramMessageId is <= 0)
        {
            throw new InvalidDataException("Идентификатор сообщения Telegram должен быть положительным.");
        }

        TelegramMessages ??= [];
        foreach (var message in TelegramMessages)
        {
            if (message is null)
            {
                throw new InvalidDataException("Список сообщений заявки содержит пустую запись.");
            }

            message.Validate();
        }
    }
}
