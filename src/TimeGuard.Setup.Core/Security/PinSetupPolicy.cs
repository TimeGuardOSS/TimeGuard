namespace TimeGuard.Setup.Core.Security;

/// <summary>Результат проверки PIN в мастере установки.</summary>
public sealed record PinValidationResult(bool IsValid, string? ErrorMessage)
{
    public static PinValidationResult Ok() => new(true, null);

    public static PinValidationResult Fail(string message) => new(false, message);
}

/// <summary>
/// Правила PIN в установщике: 4–8 цифр. Совпадают с политикой службы,
/// но проверяются локально до отправки по IPC; значение PIN не попадает в сообщения.
/// </summary>
public static class PinSetupPolicy
{
    public const int MinLength = 4;
    public const int MaxLength = 8;

    public static PinValidationResult Validate(string? pin)
    {
        if (string.IsNullOrEmpty(pin))
        {
            return PinValidationResult.Fail("Введите PIN (4–8 цифр).");
        }

        if (pin.Length is < MinLength or > MaxLength)
        {
            return PinValidationResult.Fail($"PIN должен состоять из {MinLength}–{MaxLength} цифр.");
        }

        foreach (var character in pin)
        {
            if (character is < '0' or > '9')
            {
                return PinValidationResult.Fail($"PIN должен состоять из {MinLength}–{MaxLength} цифр.");
            }
        }

        return PinValidationResult.Ok();
    }

    public static PinValidationResult ValidateWithConfirmation(string? pin, string? confirmation)
    {
        var validation = Validate(pin);
        if (!validation.IsValid)
        {
            return validation;
        }

        if (!string.Equals(pin, confirmation, StringComparison.Ordinal))
        {
            return PinValidationResult.Fail("Повтор PIN не совпадает. Введите PIN ещё раз.");
        }

        return PinValidationResult.Ok();
    }
}
