namespace TimeGuard.Service.Telegram;

/// <summary>Команда меню Telegram-бота: имя без «/» и описание для интерфейса Telegram.</summary>
public sealed record TelegramBotCommand(string Command, string Description);
