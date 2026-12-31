using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Содержимое telegram.json: токен бота, имя бота, основной родительский чат и
/// дополнительные чаты (родители и наблюдатели). Токен и chat id никогда не
/// возвращаются в IPC-снимках и не пишутся в логи.
/// </summary>
public sealed class TelegramSettings
{
    public const int CurrentVersion = 1;
    public const int DefaultDailySummaryHour = 21;
    public const int DefaultDailySummaryMinute = 0;
    public const int MaxLinkedChats = 4;
    public const string PrimaryLinkId = "primary";
    public static IReadOnlyList<int> DefaultNotificationThresholds { get; } = [10, 5, 1];
    private const int MaxChatTitleLength = 256;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Токен Telegram-бота; null — бот не настроен.</summary>
    public string? Token { get; set; }

    /// <summary>Имя бота без «@», полученное через getMe; null — ещё не проверено.</summary>
    public string? BotUsername { get; set; }

    /// <summary>Идентификатор основного привязанного родительского чата; null — нет.</summary>
    public long? ChatId { get; set; }

    /// <summary>Отображаемое имя основного привязанного чата для UI.</summary>
    public string? ChatTitle { get; set; }

    /// <summary>Дополнительные привязанные чаты (второй родитель, наблюдатели).</summary>
    public List<TelegramLinkedChat> AdditionalChats { get; set; } = [];

    /// <summary>Уведомлять о приближении остатка к настроенным порогам.</summary>
    public bool NotifyThresholds { get; set; } = true;

    /// <summary>Пороги остатка в минутах для проактивных уведомлений (по убыванию).</summary>
    public List<int> NotificationThresholdMinutes { get; set; } = [.. DefaultNotificationThresholds];

    /// <summary>Уведомлять об исчерпании дневного лимита.</summary>
    public bool NotifyLimitExhausted { get; set; } = true;

    /// <summary>Отправлять вечернюю сводку за логический день.</summary>
    public bool NotifyDailySummary { get; set; } = true;

    /// <summary>Час локального времени для вечерней сводки (0–23).</summary>
    public int DailySummaryHour { get; set; } = DefaultDailySummaryHour;

    /// <summary>Минута локального времени для вечерней сводки (0–59).</summary>
    public int DailySummaryMinute { get; set; } = DefaultDailySummaryMinute;

    /// <summary>Уведомлять о попытке запуска запрещённого приложения.</summary>
    public bool NotifyForbiddenLaunch { get; set; }

    public bool HasToken => Token is not null;

    public bool HasLinkedChat => ChatId is not null || (AdditionalChats?.Count ?? 0) > 0;

    public int LinkedChatCount => (ChatId is null ? 0 : 1) + (AdditionalChats?.Count ?? 0);

    public bool HasParentChat => ChatId is not null
        || AdditionalChats?.Any(chat => chat.Role == TelegramChatRole.Parent) == true;

    /// <summary>Список всех привязанных чатов, включая основной как «primary».</summary>
    public IReadOnlyList<LinkedTelegramChat> GetLinkedChats()
    {
        var result = new List<LinkedTelegramChat>(LinkedChatCount);
        if (ChatId is { } primaryId)
        {
            result.Add(new LinkedTelegramChat(
                PrimaryLinkId,
                primaryId,
                ChatTitle,
                TelegramChatRole.Parent));
        }

        if (AdditionalChats is not null)
        {
            foreach (var chat in AdditionalChats)
            {
                if (chat is null)
                {
                    continue;
                }

                result.Add(new LinkedTelegramChat(chat.LinkId, chat.ChatId, chat.ChatTitle, chat.Role));
            }
        }

        return result;
    }

    public LinkedTelegramChat? FindChatById(long chatId) =>
        GetLinkedChats().FirstOrDefault(chat => chat.ChatId == chatId);

    public LinkedTelegramChat? FindChatByLinkId(string? linkId) =>
        string.IsNullOrWhiteSpace(linkId)
            ? null
            : GetLinkedChats().FirstOrDefault(chat =>
                string.Equals(chat.LinkId, linkId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Глубокая копия настроек Telegram.</summary>
    public TelegramSettings Clone()
    {
        return new TelegramSettings
        {
            Version = Version,
            Token = Token,
            BotUsername = BotUsername,
            ChatId = ChatId,
            ChatTitle = ChatTitle,
            AdditionalChats = AdditionalChats is null
                ? []
                : AdditionalChats
                    .Select(chat => chat is null ? null! : chat.Clone())
                    .ToList(),
            NotifyThresholds = NotifyThresholds,
            NotificationThresholdMinutes = NotificationThresholdMinutes is null
                ? [.. DefaultNotificationThresholds]
                : [.. NotificationThresholdMinutes],
            NotifyLimitExhausted = NotifyLimitExhausted,
            NotifyDailySummary = NotifyDailySummary,
            DailySummaryHour = DailySummaryHour,
            DailySummaryMinute = DailySummaryMinute,
            NotifyForbiddenLaunch = NotifyForbiddenLaunch,
        };
    }

    public TelegramNotificationSettings GetNotificationSettings() =>
        new(
            NotifyThresholds,
            NotificationThresholdMinutes is null
                ? [.. DefaultNotificationThresholds]
                : [.. NotificationThresholdMinutes],
            NotifyLimitExhausted,
            NotifyDailySummary,
            DailySummaryHour,
            DailySummaryMinute,
            NotifyForbiddenLaunch);

    /// <summary>Проверяет согласованность и формат сохраняемых данных Telegram.</summary>
    public void Validate()
    {
        if (Version != CurrentVersion)
        {
            throw new InvalidDataException(
                $"Неподдерживаемая версия настроек Telegram: {Version} (ожидается {CurrentVersion}).");
        }

        if (Token is not null && !TelegramToken.IsValid(Token))
        {
            throw new InvalidDataException("Токен Telegram-бота имеет неверный формат.");
        }

        if (BotUsername is not null && !TelegramToken.IsValidUsername(BotUsername))
        {
            throw new InvalidDataException("Имя Telegram-бота имеет неверный формат.");
        }

        if (ChatTitle is not null
            && (string.IsNullOrWhiteSpace(ChatTitle) || ChatTitle.Length > MaxChatTitleLength))
        {
            throw new InvalidDataException("Название привязанного чата пустое или слишком длинное.");
        }

        if (ChatId is 0)
        {
            throw new InvalidDataException("Идентификатор привязанного чата не может быть нулевым.");
        }

        if (ChatTitle is not null && ChatId is null)
        {
            throw new InvalidDataException("Название чата указано без идентификатора привязанного чата.");
        }

        AdditionalChats ??= [];
        if (AdditionalChats.Count > MaxLinkedChats)
        {
            throw new InvalidDataException(
                $"К Telegram-боту можно привязать не более {MaxLinkedChats} чатов.");
        }

        var chatIds = new HashSet<long>();
        if (ChatId is { } primaryId)
        {
            chatIds.Add(primaryId);
        }

        var linkIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ChatId is not null)
        {
            linkIds.Add(PrimaryLinkId);
        }

        foreach (var chat in AdditionalChats)
        {
            if (chat is null)
            {
                throw new InvalidDataException("Список дополнительных чатов содержит пустую запись.");
            }

            chat.Validate();
            if (!chatIds.Add(chat.ChatId))
            {
                throw new InvalidDataException("Один и тот же чат Telegram привязан несколько раз.");
            }

            if (string.Equals(chat.LinkId, PrimaryLinkId, StringComparison.OrdinalIgnoreCase)
                || !linkIds.Add(chat.LinkId))
            {
                throw new InvalidDataException("Ключи привязанных чатов Telegram должны быть уникальными.");
            }
        }

        if (LinkedChatCount > MaxLinkedChats)
        {
            throw new InvalidDataException(
                $"К Telegram-боту можно привязать не более {MaxLinkedChats} чатов.");
        }

        if (Token is null && BotUsername is not null)
        {
            throw new InvalidDataException("Имя бота не может быть задано без токена.");
        }

        if (Token is null && HasLinkedChat)
        {
            throw new InvalidDataException("Привязанный чат не может существовать без токена бота.");
        }

        NotificationThresholdMinutes ??= [.. DefaultNotificationThresholds];
        int? previousThreshold = null;
        foreach (var threshold in NotificationThresholdMinutes)
        {
            if (threshold is < 1 or > 1440)
            {
                throw new InvalidDataException(
                    $"Порог уведомления Telegram должен быть от 1 до 1440 минут, получено {threshold}.");
            }

            if (previousThreshold is not null && threshold >= previousThreshold.Value)
            {
                throw new InvalidDataException(
                    "Пороги уведомлений Telegram должны быть уникальными и идти строго по убыванию.");
            }

            previousThreshold = threshold;
        }

        if (DailySummaryHour is < 0 or > 23)
        {
            throw new InvalidDataException(
                $"Час вечерней сводки должен быть от 0 до 23, получено {DailySummaryHour}.");
        }

        if (DailySummaryMinute is < 0 or > 59)
        {
            throw new InvalidDataException(
                $"Минута вечерней сводки должна быть от 0 до 59, получена {DailySummaryMinute}.");
        }
    }
}

/// <summary>Запись привязанного чата с несекретным ключом для внутреннего использования службы.</summary>
public sealed record LinkedTelegramChat(
    string LinkId,
    long ChatId,
    string? ChatTitle,
    TelegramChatRole Role);
