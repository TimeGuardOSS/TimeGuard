namespace TimeGuard.Ipc.Contracts;

/// <summary>Роль привязанного чата Telegram.</summary>
public enum TelegramChatRole
{
    /// <summary>Родительский чат: получает заявки, может одобрять, отклонять и управлять послаблениями.</summary>
    Parent = 0,

    /// <summary>Чат наблюдателя: получает уведомления и сводки, но не может одобрять и управлять.</summary>
    Observer = 1,
}
