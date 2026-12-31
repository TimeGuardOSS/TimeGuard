namespace TimeGuard.Service.Security;

/// <summary>
/// Проверка и смена PIN, ограничение попыток подбора. Хранит только PBKDF2-верификатор
/// и счётчик попыток; открытый PIN нигде не сохраняется.
/// </summary>
public interface IPinService
{
    /// <summary>Загружает данные PIN при старте службы. Вызывается один раз.</summary>
    void Initialize(PinData data);

    /// <summary>Установлен ли PIN.</summary>
    bool IsPinSet { get; }

    /// <summary>
    /// Проверяет PIN с учётом ограничения попыток. Неудачная попытка увеличивает
    /// сохраняемый счётчик, успешная — сбрасывает его.
    /// </summary>
    PinVerificationResult Verify(string? pin);

    /// <summary>
    /// Устанавливает PIN, если он ещё не задан, или меняет существующий при условии
    /// совпадения текущего PIN. Неверный формат нового PIN — <see cref="ArgumentException"/>.
    /// </summary>
    PinChangeResult ChangePin(string? currentPin, string newPin);
}
