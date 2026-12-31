using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Состояние привязки чата Telegram: одноразовый код, срок его действия, роль
/// будущего чата и нормализация названия чата. Не выполняет сохранение и не
/// блокирует — владелец (<see cref="TelegramBotService"/>) вызывает методы под своим lock.
/// </summary>
internal sealed class TelegramPairingState
{
    private const string DefaultChatTitle = "Родительский чат";
    private const int MaxChatTitleLength = 256;

    private string? _code;
    private DateTimeOffset? _expiresAtUtc;
    private TelegramChatRole _role = TelegramChatRole.Parent;

    public string? Code => _code;

    public DateTimeOffset? ExpiresAtUtc => _expiresAtUtc;

    public TelegramChatRole Role => _role;

    public void Clear()
    {
        _code = null;
        _expiresAtUtc = null;
        _role = TelegramChatRole.Parent;
    }

    public string CreateCode(DateTimeOffset now, TelegramChatRole role = TelegramChatRole.Parent)
    {
        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role), role, "Неизвестная роль чата Telegram.");
        }

        _role = role;
        _code = TelegramPairingCode.Generate();
        _expiresAtUtc = now + TelegramPairingCode.Lifetime;
        return _code;
    }

    public void ExpireIfNeeded(DateTimeOffset now)
    {
        if (_code is not null && _expiresAtUtc is { } expiresAt && now >= expiresAt)
        {
            Clear();
        }
    }

    /// <summary>
    /// Проверяет код по сроку и значению. При успехе код не очищается: владелец
    /// очищает его после сохранения привязки, чтобы сбой записи не терял код.
    /// </summary>
    public TelegramPairingOutcome ValidateCode(string? code, DateTimeOffset now)
    {
        if (_code is null)
        {
            return TelegramPairingOutcome.InvalidCode;
        }

        if (_expiresAtUtc is null || now >= _expiresAtUtc)
        {
            Clear();
            return TelegramPairingOutcome.ExpiredCode;
        }

        var normalized = TelegramPairingCode.Normalize(code);
        return string.Equals(normalized, _code, StringComparison.Ordinal)
            ? TelegramPairingOutcome.Linked
            : TelegramPairingOutcome.InvalidCode;
    }

    public static string NormalizeChatTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return DefaultChatTitle;
        }

        var trimmed = title.Trim();
        return trimmed.Length > MaxChatTitleLength
            ? trimmed[..MaxChatTitleLength]
            : trimmed;
    }
}
