namespace TimeGuard.Ipc.Contracts;

/// <summary>Команда Telegram-бота с описанием для списка в интерфейсе.</summary>
public sealed record IpcTelegramBotCommand(string Command, string Description);
