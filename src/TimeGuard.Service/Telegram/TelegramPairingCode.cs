using System.Security.Cryptography;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Одноразовый код привязки родительского чата: 8 символов из криптостойкого
/// генератора без похожих друг на друга символов, срок жизни 10 минут.
/// </summary>
public static class TelegramPairingCode
{
    public const int Length = 8;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    // Без 0/O, 1/I/L, чтобы код было удобно перепечатать вручную.
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string Generate()
    {
        var chars = new char[Length];
        for (var index = 0; index < chars.Length; index++)
        {
            chars[index] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new string(chars);
    }

    /// <summary>Приводит введённый код к каноническому виду: без пробелов и в верхнем регистре.</summary>
    public static string Normalize(string? code) =>
        string.IsNullOrWhiteSpace(code) ? string.Empty : code.Trim().ToUpperInvariant();
}
