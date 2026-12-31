using System.Security.Cryptography;

namespace TimeGuard.Service.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256 для PIN. Открытый PIN не сохраняется и не журналируется:
/// в хранилище попадают только соль, итерации и хеш.
/// </summary>
internal static class PinHasher
{
    public const string AlgorithmName = "PBKDF2-HMAC-SHA256";
    public const int SaltSizeBytes = 16;
    public const int HashSizeBytes = 32;

    public static PinCredential Hash(string pin, int iterations)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var hash = Derive(pin, salt, iterations);

        return new PinCredential
        {
            Algorithm = AlgorithmName,
            Iterations = iterations,
            Salt = Convert.ToBase64String(salt),
            Hash = Convert.ToBase64String(hash),
        };
    }

    public static bool Verify(PinCredential credential, string pin)
    {
        var salt = Convert.FromBase64String(credential.Salt);
        var expected = Convert.FromBase64String(credential.Hash);
        var actual = Rfc2898DeriveBytes.Pbkdf2(
            pin,
            salt,
            credential.Iterations,
            HashAlgorithmName.SHA256,
            expected.Length);

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public static void ValidatePin(string? pin, PinOptions options)
    {
        if (string.IsNullOrEmpty(pin)
            || pin.Length < options.MinLength
            || pin.Length > options.MaxLength)
        {
            throw new ArgumentException(
                $"PIN должен состоять из {options.MinLength}–{options.MaxLength} цифр.",
                nameof(pin));
        }

        foreach (var character in pin)
        {
            if (character is < '0' or > '9')
            {
                throw new ArgumentException(
                    $"PIN должен состоять из {options.MinLength}–{options.MaxLength} цифр.",
                    nameof(pin));
            }
        }
    }

    private static byte[] Derive(string pin, byte[] salt, int iterations)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            pin,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            HashSizeBytes);
    }
}
