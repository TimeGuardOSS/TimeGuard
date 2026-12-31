using System.Globalization;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Локальная проверка формата токена Telegram-бота до отправки в службу:
/// положительный числовой id и секрет из URL-безопасных символов через двоеточие.
/// Повторяет правила <c>TelegramToken</c> службы, не раскрывая токен в сообщениях.
/// </summary>
public static class TelegramTokenRules
{
    private const int MaxBotIdDigits = 19;
    private const int MaxSecretLength = 128;

    public static bool IsValid(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var colon = token.IndexOf(':');
        if (colon <= 0 || colon != token.LastIndexOf(':'))
        {
            return false;
        }

        var idPart = token.AsSpan(0, colon);
        if (idPart.Length > MaxBotIdDigits || !IsAsciiDigits(idPart))
        {
            return false;
        }

        if (!long.TryParse(idPart, NumberStyles.None, CultureInfo.InvariantCulture, out var botId)
            || botId <= 0)
        {
            return false;
        }

        var secret = token.AsSpan(colon + 1);
        if (secret.Length is < 1 or > MaxSecretLength)
        {
            return false;
        }

        foreach (var symbol in secret)
        {
            if (!char.IsAsciiLetterOrDigit(symbol) && symbol is not '_' and not '-')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAsciiDigits(ReadOnlySpan<char> value)
    {
        foreach (var symbol in value)
        {
            if (!char.IsAsciiDigit(symbol))
            {
                return false;
            }
        }

        return true;
    }
}
