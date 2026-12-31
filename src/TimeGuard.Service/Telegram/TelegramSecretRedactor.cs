namespace TimeGuard.Service.Telegram;

/// <summary>
/// Удаляет токен Telegram-бота из текстов ошибок и описаний перед сохранением,
/// логированием или возвратом в IPC. Скрывает как исходный токен, так и его
/// URL-экранированную форму, а также ограничивает длину строки.
/// </summary>
internal static class TelegramSecretRedactor
{
    public const string Mask = "***";
    private const int DefaultMaxLength = 500;

    public static string Redact(string? value, string? token, int maxLength = DefaultMaxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var result = value.Trim();
        if (!string.IsNullOrEmpty(token))
        {
            result = result.Replace(token, Mask, StringComparison.Ordinal);
            var escaped = Uri.EscapeDataString(token);
            if (!string.Equals(escaped, token, StringComparison.Ordinal))
            {
                result = result.Replace(escaped, Mask, StringComparison.Ordinal);
            }
        }

        if (result.Length > maxLength)
        {
            result = result[..maxLength];
        }

        return result;
    }
}
