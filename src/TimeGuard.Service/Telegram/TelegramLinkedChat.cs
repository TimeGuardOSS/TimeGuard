using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Дополнительный привязанный чат Telegram (родитель или наблюдатель). Идентификатор
/// чата хранится только локально и не возвращается в IPC-снимках; наружу отдаётся
/// несекретный ключ <see cref="LinkId"/> для отвязки.
/// </summary>
public sealed class TelegramLinkedChat
{
    private const int MaxLinkIdLength = 32;
    private const int MaxChatTitleLength = 256;

    public string LinkId { get; set; } = string.Empty;

    public long ChatId { get; set; }

    public string? ChatTitle { get; set; }

    public TelegramChatRole Role { get; set; } = TelegramChatRole.Parent;

    public TelegramLinkedChat Clone() => new()
    {
        LinkId = LinkId,
        ChatId = ChatId,
        ChatTitle = ChatTitle,
        Role = Role,
    };

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(LinkId) || LinkId.Length > MaxLinkIdLength)
        {
            throw new InvalidDataException("Ключ привязанного чата Telegram пустой или слишком длинный.");
        }

        if (ChatId == 0)
        {
            throw new InvalidDataException("Идентификатор привязанного чата Telegram не может быть нулевым.");
        }

        if (ChatTitle is not null
            && (string.IsNullOrWhiteSpace(ChatTitle) || ChatTitle.Length > MaxChatTitleLength))
        {
            throw new InvalidDataException("Название привязанного чата Telegram пустое или слишком длинное.");
        }

        if (!Enum.IsDefined(Role))
        {
            throw new InvalidDataException($"Неизвестная роль привязанного чата Telegram: {(int)Role}.");
        }
    }
}
