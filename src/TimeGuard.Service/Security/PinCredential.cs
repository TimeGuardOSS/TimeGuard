namespace TimeGuard.Service.Security;

/// <summary>
/// Сохраняемый верификатор PIN: только алгоритм, соль, итерации и PBKDF2-хеш.
/// Открытый PIN сюда не попадает.
/// </summary>
public sealed class PinCredential
{
    public string Algorithm { get; set; } = PinHasher.AlgorithmName;

    public int Iterations { get; set; }

    public string Salt { get; set; } = string.Empty;

    public string Hash { get; set; } = string.Empty;

    public PinCredential Clone()
    {
        return new PinCredential
        {
            Algorithm = Algorithm,
            Iterations = Iterations,
            Salt = Salt,
            Hash = Hash,
        };
    }

    public void Validate()
    {
        if (!string.Equals(Algorithm, PinHasher.AlgorithmName, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Неподдерживаемый алгоритм PIN: «{Algorithm}».");
        }

        if (Iterations is < PinOptions.MinSupportedIterations or > PinOptions.MaxSupportedIterations)
        {
            throw new InvalidDataException(
                $"Число итераций PIN должно быть в диапазоне {PinOptions.MinSupportedIterations}–{PinOptions.MaxSupportedIterations}.");
        }

        ValidateBase64Length(Salt, PinHasher.SaltSizeBytes, nameof(Salt));
        ValidateBase64Length(Hash, PinHasher.HashSizeBytes, nameof(Hash));
    }

    private static void ValidateBase64Length(string? value, int expectedBytes, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException($"Поле PIN «{fieldName}» не может быть пустым.");
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(value);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException($"Поле PIN «{fieldName}» не является корректным Base64.", ex);
        }

        if (bytes.Length != expectedBytes)
        {
            throw new InvalidDataException(
                $"Поле PIN «{fieldName}» должно содержать {expectedBytes} байт.");
        }
    }
}
