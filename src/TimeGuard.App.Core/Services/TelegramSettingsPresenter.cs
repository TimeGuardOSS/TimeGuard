using System.Globalization;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Чистое формирование текстов секции Telegram для интерфейса: статусы токена,
/// подписи привязки, deep link и подсказки. Не меняет состояние и не обращается
/// к службе, поэтому проверяется без WPF и таймеров.
/// </summary>
internal static class TelegramSettingsPresenter
{
    public static string FormatBotUsername(string? botUsername)
    {
        if (string.IsNullOrWhiteSpace(botUsername))
        {
            return string.Empty;
        }

        var normalized = botUsername.Trim().TrimStart('@');
        return normalized.Length == 0 ? string.Empty : "@" + normalized;
    }

    public static string FormatTokenStatusTitle(TelegramBotStatus status) => status switch
    {
        TelegramBotStatus.Checking => "Проверка токена…",
        TelegramBotStatus.Ready => "Бот готов к работе",
        TelegramBotStatus.Error => "Ошибка проверки токена",
        _ => "Токен не задан",
    };

    public static string FormatTokenStatusDescription(TelegramBotStatus status) => status switch
    {
        TelegramBotStatus.Checking =>
            "Служба проверяет токен через Telegram Bot API. Это может занять несколько секунд.",
        TelegramBotStatus.Ready =>
            "Токен проверен, бот готов принимать сообщения. Привязанный чат получает заявки ребёнка на дополнительное время.",
        TelegramBotStatus.Error =>
            "Токен не прошёл проверку. Проверьте токен или подключение к интернету и сохраните токен снова.",
        _ =>
            "Создайте бота у @BotFather, скопируйте токен и сохраните его здесь.",
    };

    public static string FormatTokenErrorText(bool hasTokenError, string? lastError)
    {
        if (!hasTokenError)
        {
            return string.Empty;
        }

        return string.IsNullOrWhiteSpace(lastError)
            ? "Не удалось проверить токен. Проверьте подключение к интернету и сохраните токен ещё раз."
            : lastError;
    }

    public static string FormatBotStatusTitle(
        TelegramBotStatus status,
        TelegramPollingState pollingState) =>
        status == TelegramBotStatus.Error && pollingState == TelegramPollingState.Error
            ? "Ошибка связи с Telegram"
            : FormatTokenStatusTitle(status);

    public static string FormatBotStatusDescription(
        TelegramBotStatus status,
        TelegramPollingState pollingState) =>
        status == TelegramBotStatus.Error && pollingState == TelegramPollingState.Error
            ? "Токен сохранён, но long polling не получает обновления от Telegram. Проверьте интернет и доступ к Telegram; служба повторит попытку автоматически."
            : FormatTokenStatusDescription(status);

    public static string FormatPollingStatusTitle(
        TelegramPollingState pollingState,
        bool tokenConfigured) => pollingState switch
    {
        TelegramPollingState.Active => "Polling активен",
        TelegramPollingState.Starting => "Polling запускается…",
        TelegramPollingState.Error => "Ошибка polling",
        _ => tokenConfigured ? "Polling остановлен" : "Polling не запущен",
    };

    public static string FormatPollingStatusDescription(
        TelegramPollingState pollingState,
        bool tokenConfigured) => pollingState switch
    {
        TelegramPollingState.Active =>
            "Long polling получает обновления из Telegram; бот готов принимать команды и заявки.",
        TelegramPollingState.Starting =>
            "Служба проверяет токен и готовится принимать обновления Telegram.",
        TelegramPollingState.Error =>
            "Служба не получила ответ от Telegram и повторит запрос автоматически с паузой.",
        _ => tokenConfigured
            ? "Long polling остановлен: бот не получает команды и заявки. Исправьте ошибку и сохраните токен снова."
            : "После сохранения токена служба автоматически запустит long polling.",
    };

    public static string FormatLastPollingSuccessText(
        DateTimeOffset? lastPollingSuccessAtUtc,
        DateTimeOffset now,
        TimeZoneInfo timeZone)
    {
        if (lastPollingSuccessAtUtc is not { } successAt)
        {
            return "Последнее успешное обновление: ещё не было.";
        }

        return $"Последнее успешное обновление: {FormatLocalTimestamp(successAt, now, timeZone)}.";
    }

    public static string FormatLastPollingErrorText(
        string? lastPollingError,
        DateTimeOffset? lastPollingErrorAtUtc,
        DateTimeOffset now,
        TimeZoneInfo timeZone)
    {
        if (string.IsNullOrWhiteSpace(lastPollingError))
        {
            return "Последняя ошибка polling: нет.";
        }

        var error = lastPollingError.Trim();
        return lastPollingErrorAtUtc is { } errorAt
            ? $"Последняя ошибка polling ({FormatLocalTimestamp(errorAt, now, timeZone)}): {error}"
            : $"Последняя ошибка polling: {error}";
    }

    public static string FormatApproverText(
        bool tokenConfigured,
        TelegramBotStatus status,
        bool isChatLinked,
        string? linkedChatTitle)
    {
        string remote;
        if (!tokenConfigured)
        {
            remote = "Удалённое одобрение недоступно: сначала сохраните токен бота и привяжите родительский чат.";
        }
        else if (!isChatLinked)
        {
            remote = "Удалённое одобрение недоступно: родительский чат ещё не привязан.";
        }
        else
        {
            var title = string.IsNullOrWhiteSpace(linkedChatTitle)
                ? "родительский чат"
                : $"«{linkedChatTitle.Trim()}»";
            remote = status == TelegramBotStatus.Ready
                ? $"Одобрять и отклонять заявки могут участники привязанного чата {title}; сообщения и кнопки из других чатов игнорируются."
                : $"Чат {title} привязан, но бот сейчас не готов принимать заявки. После восстановления связи одобрять заявки смогут участники этого чата.";
        }

        return remote +
               " Локально дополнительное время может выдать администратор или пользователь с PIN в приложении TimeGuard.";
    }

    private static string FormatLocalTimestamp(
        DateTimeOffset valueUtc,
        DateTimeOffset nowUtc,
        TimeZoneInfo timeZone)
    {
        var local = TimeZoneInfo.ConvertTime(valueUtc, timeZone);
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, timeZone);
        return local.Date == localNow.Date
            ? local.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : local.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public static string FormatLinkedChatText(bool isChatLinked, string? linkedChatTitle)
    {
        if (!isChatLinked)
        {
            return string.Empty;
        }

        var title = string.IsNullOrWhiteSpace(linkedChatTitle)
            ? "Родительский чат"
            : linkedChatTitle.Trim();
        return $"Чат привязан: {title}";
    }

    public static string BuildPairingDeepLink(
        bool hasPairingCode,
        string? botUsername,
        string pairingCode)
    {
        if (!hasPairingCode || string.IsNullOrWhiteSpace(botUsername))
        {
            return string.Empty;
        }

        var username = botUsername.Trim().TrimStart('@');
        return username.Length == 0
            ? string.Empty
            : $"https://t.me/{username}?start={pairingCode}";
    }

    public static string BuildPairingLinkText(string deepLink) =>
        deepLink.Length == 0 ? string.Empty : deepLink["https://".Length..];

    public static string BuildPairingCodeExpiryText(
        bool hasPairingCode,
        DateTimeOffset? expiresAt,
        DateTimeOffset now,
        TimeZoneInfo localTimeZone)
    {
        if (!hasPairingCode || expiresAt is not { } expiry)
        {
            return string.Empty;
        }

        var remaining = expiry - now;
        if (remaining <= TimeSpan.Zero)
        {
            return "Срок действия кода истёк.";
        }

        var local = TimeZoneInfo.ConvertTime(expiry, localTimeZone);
        var minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        return $"Код действует до {local.ToString("HH:mm", CultureInfo.InvariantCulture)}, осталось {minutes} мин.";
    }

    public static string BuildPairingHintText(
        bool isChatLinked,
        bool isTokenConfigured,
        TelegramBotStatus status,
        bool hasPairingCode,
        bool hasBotUsername,
        string botUsernameText,
        string pairingCommandText,
        string pairingLinkText,
        bool hasPairingDeepLink)
    {
        if (!isTokenConfigured)
        {
            return "Сначала сохраните токен Telegram-бота и дождитесь успешной проверки.";
        }

        if (status == TelegramBotStatus.Checking)
        {
            return "Дождитесь окончания проверки токена, затем создайте код привязки.";
        }

        if (status == TelegramBotStatus.Error)
        {
            return "Исправьте ошибку токена, чтобы создать код привязки.";
        }

        if (hasPairingCode)
        {
            if (hasPairingDeepLink)
            {
                return $"Отсканируйте QR-код или откройте ссылку {pairingLinkText} — Telegram откроет бота {botUsernameText} и подставит код. Можно также отправить команду {pairingCommandText}. Код одноразовый и действует ограниченное время.";
            }

            return hasBotUsername
                ? $"Откройте чат с ботом {botUsernameText} и отправьте команду {pairingCommandText}. Код одноразовый и действует ограниченное время."
                : $"Отправьте боту команду {pairingCommandText}. Код одноразовый и действует ограниченное время.";
        }

        var action = isChatLinked
            ? "Нажмите «Добавить родительский чат» или «Добавить чат наблюдателя»"
            : "Нажмите «Добавить родительский чат»";
        return hasBotUsername
            ? $"{action} и отправьте боту {botUsernameText} команду /start с этим кодом."
            : $"{action} и отправьте боту команду /start с этим кодом.";
    }
}
