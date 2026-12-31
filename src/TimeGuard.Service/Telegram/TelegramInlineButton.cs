namespace TimeGuard.Service.Telegram;

/// <summary>Кнопка inline-клавиатуры Telegram: текст и callback_data.</summary>
public sealed record TelegramInlineButton(string Text, string CallbackData);
