using System.Globalization;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Проверка формата токена Telegram-бота и имени бота без сетевых вызовов.
/// Токен имеет вид «числовой id:секрет» и пригоден для пути URL без экранирования.
/// </summary>
public static class TelegramToken
{
    private const int MaxBotIdDigits = 19;
    private const int MaxSecretLength = 128;
    private const int MaxUsernameLength = 64;

    /// <summary>Проверяет формат токена бота: положительный числовой id и секрет из URL-безопасных символов.</summary>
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

        if (!long.TryParse(idPart, NumberStyles.None, CultureInfo.InvariantCulture, out var botId) || botId <= 0)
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

    /// <summary>Проверяет имя бота, сохраняемое без ведущего символа «@».</summary>
    public static bool IsValidUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > MaxUsernameLength)
        {
            return false;
        }

        foreach (var symbol in username)
        {
            if (!char.IsAsciiLetterOrDigit(symbol) && symbol != '_')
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
