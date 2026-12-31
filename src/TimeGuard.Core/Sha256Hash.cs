using System.Security.Cryptography;

namespace TimeGuard.Core;

/// <summary>Работа с SHA-256: нормализация шестнадцатеричной строки и вычисление хеша.</summary>
public static class Sha256Hash
{
    public const int HexLength = 64;

    /// <summary>Приводит хеш к нижнему регистру; бросает FormatException при неверном формате.</summary>
    public static string Normalize(string hash)
    {
        if (!TryNormalize(hash, out var normalized))
        {
            throw new FormatException(
                $"Хеш SHA-256 должен состоять из {HexLength} шестнадцатеричных символов.");
        }

        return normalized;
    }

    /// <summary>Проверяет и нормализует хеш. Пробелы по краям игнорируются.</summary>
    public static bool TryNormalize(string? hash, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(hash))
        {
            return false;
        }

        var candidate = hash.Trim();
        if (candidate.Length != HexLength || !candidate.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        normalized = candidate.ToLowerInvariant();
        return true;
    }

    /// <summary>SHA-256 байтового массива в виде 64 hex-символов нижнего регистра.</summary>
    public static string Compute(ReadOnlySpan<byte> data) =>
        Convert.ToHexStringLower(SHA256.HashData(data));
}
