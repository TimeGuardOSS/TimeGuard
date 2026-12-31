namespace TimeGuard.Service.Telegram;

/// <summary>
/// Ошибка обращения к Telegram Bot API: HTTP-ошибка, ошибка сети, таймаут или
/// некорректный ответ. Сообщение и описание не содержат токен бота.
/// </summary>
public sealed class TelegramBotApiException : Exception
{
    public TelegramBotApiException(string method, int? errorCode, string description)
        : base(BuildMessage(method, errorCode, description))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        Method = method;
        ErrorCode = errorCode;
        Description = description;
    }

    /// <summary>Метод Bot API (например, getMe или sendMessage).</summary>
    public string Method { get; }

    /// <summary>Код ошибки Telegram или HTTP; null для сетевых ошибок и таймаута.</summary>
    public int? ErrorCode { get; }

    /// <summary>Описание ошибки без токена бота.</summary>
    public string Description { get; }

    /// <summary>Токен отклонён Telegram (HTTP 401).</summary>
    public bool IsUnauthorized => ErrorCode == 401;

    /// <summary>Telegram сообщает, что новое содержимое сообщения совпадает с текущим.</summary>
    public bool IsMessageNotModified =>
        ErrorCode == 400
        && Description.Contains("message is not modified", StringComparison.OrdinalIgnoreCase);

    private static string BuildMessage(string method, int? errorCode, string description) =>
        errorCode is { } code
            ? $"Ошибка Telegram Bot API ({method}, код {code}): {description}"
            : $"Ошибка Telegram Bot API ({method}): {description}";
}
