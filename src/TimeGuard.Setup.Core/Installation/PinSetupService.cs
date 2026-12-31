using TimeGuard.Setup.Core.Logging;
using TimeGuard.Setup.Core.Security;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Повторяет попытку установить PIN, пока служба запускается и открывает IPC-канал.</summary>
public sealed class PinSetupService
{
    public const int DefaultMaxAttempts = 20;
    public static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(500);

    private readonly int _maxAttempts;
    private readonly TimeSpan _retryDelay;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public PinSetupService(
        int maxAttempts = DefaultMaxAttempts,
        TimeSpan? retryDelay = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        if (maxAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), maxAttempts, "Число попыток должно быть положительным.");
        }

        _maxAttempts = maxAttempts;
        _retryDelay = retryDelay ?? DefaultRetryDelay;
        if (_retryDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retryDelay), _retryDelay, "Задержка не может быть отрицательной.");
        }

        _delay = delay ?? Task.Delay;
    }

    public async Task<PinSetupResult> SetInitialPinAsync(
        IPinSetter setter,
        string pin,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(setter);
        ArgumentNullException.ThrowIfNull(log);

        var validation = PinSetupPolicy.Validate(pin);
        if (!validation.IsValid)
        {
            log.Warn($"PIN не установлен: {validation.ErrorMessage}");
            return PinSetupResult.Failed(validation.ErrorMessage ?? "Некорректный PIN.");
        }

        string? lastMessage = null;
        for (var attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            PinSetupResult result;
            try
            {
                result = await setter.SetInitialPinAsync(pin, log, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Текст исключения IPC не содержит PIN; на всякий случай не логируем аргументы вызова.
                result = new PinSetupResult(false, true, $"Ошибка связи со службой: {ex.Message}");
            }

            if (result.Succeeded)
            {
                log.Info($"PIN установлен через службу (попытка {attempt}).");
                return result;
            }

            lastMessage = result.Message;
            if (!result.Retryable)
            {
                log.Warn($"Служба отклонила установку PIN: {result.Message}");
                return result;
            }

            if (attempt < _maxAttempts)
            {
                log.Info($"Служба ещё не готова принять PIN (попытка {attempt} из {_maxAttempts}): {result.Message}");
                await _delay(_retryDelay, cancellationToken).ConfigureAwait(false);
            }
        }

        var message = $"Не удалось установить PIN: служба не ответила за {_maxAttempts} попыток. {lastMessage}".Trim();
        log.Warn(message);
        return PinSetupResult.Failed(message);
    }
}
