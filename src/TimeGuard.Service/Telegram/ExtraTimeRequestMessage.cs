namespace TimeGuard.Service.Telegram;

/// <summary>Ссылка на карточку заявки в конкретном чате Telegram.</summary>
public sealed class ExtraTimeRequestMessage
{
    public long ChatId { get; set; }

    public long MessageId { get; set; }

    public ExtraTimeRequestMessage Clone() => new()
    {
        ChatId = ChatId,
        MessageId = MessageId,
    };

    public void Validate()
    {
        if (ChatId == 0)
        {
            throw new InvalidDataException("Идентификатор чата Telegram в заявке не может быть нулевым.");
        }

        if (MessageId <= 0)
        {
            throw new InvalidDataException("Идентификатор сообщения Telegram в заявке должен быть положительным.");
        }
    }
}
