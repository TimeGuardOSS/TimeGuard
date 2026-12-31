namespace TimeGuard.Service.Security;

/// <summary>
/// Содержимое pin.json: верификатор PIN и счётчик неудачных попыток.
/// Счётчик и время блокировки сохраняются, чтобы перезапуск службы не сбрасывал ограничение.
/// </summary>
public sealed class PinData
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    public PinCredential? Pin { get; set; }

    public int FailedAttempts { get; set; }

    public DateTimeOffset? LockedUntilUtc { get; set; }

    public PinData Clone()
    {
        return new PinData
        {
            Version = Version,
            Pin = Pin?.Clone(),
            FailedAttempts = FailedAttempts,
            LockedUntilUtc = LockedUntilUtc,
        };
    }

    public void Validate()
    {
        if (Version != CurrentVersion)
        {
            throw new InvalidDataException($"Неподдерживаемая версия данных PIN: {Version}.");
        }

        if (FailedAttempts is < 0 or > 1_000)
        {
            throw new InvalidDataException("Некорректный счётчик неудачных попыток PIN.");
        }

        if (Pin is null)
        {
            if (FailedAttempts != 0 || LockedUntilUtc is not null)
            {
                throw new InvalidDataException("Данные попыток PIN не могут существовать без установленного PIN.");
            }

            return;
        }

        Pin.Validate();
    }
}
