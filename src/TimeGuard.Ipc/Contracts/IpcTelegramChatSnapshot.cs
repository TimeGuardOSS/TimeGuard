namespace TimeGuard.Ipc.Contracts;

/// <summary>Привязанный чат Telegram без идентификатора чата.</summary>
public sealed record IpcTelegramChatSnapshot
{
    /// <summary>Несекретный ключ записи для отвязки конкретного чата.</summary>
    public string LinkId { get; init; } = string.Empty;

    /// <summary>Отображаемое имя чата.</summary>
    public string Title { get; init; } = string.Empty;

    public TelegramChatRole Role { get; init; }
}
