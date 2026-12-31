using Microsoft.Extensions.Logging;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Security;

/// <summary>
/// Потокобезопасная проверка и смена PIN. Все операции сериализуются, поэтому
/// параллельные попытки не обходят ограничение; изменения сначала сохраняются
/// в pin.json и только потом применяются в памяти.
/// </summary>
public sealed class PinService : IPinService
{
    private readonly object _sync = new();
    private readonly IPinStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly PinOptions _options;
    private readonly PinAttemptEvaluator _attemptEvaluator;
    private readonly ILogger<PinService> _logger;
    private PinData? _data;

    public PinService(
        IPinStore store,
        TimeProvider timeProvider,
        PinOptions options,
        ILogger<PinService> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _store = store;
        _timeProvider = timeProvider;
        _options = options;
        _attemptEvaluator = new PinAttemptEvaluator(options);
        _logger = logger;
    }

    public void Initialize(PinData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        data.Validate();

        lock (_sync)
        {
            if (_data is not null)
            {
                throw new InvalidOperationException("Данные PIN уже инициализированы.");
            }

            _data = data.Clone();
        }
    }

    public bool IsPinSet
    {
        get
        {
            lock (_sync)
            {
                return Current.Pin is not null;
            }
        }
    }

    public PinVerificationResult Verify(string? pin)
    {
        lock (_sync)
        {
            var current = Current;
            var now = Now();
            var (candidate, result) = _attemptEvaluator.Evaluate(current, pin, now);
            if (candidate is not null)
            {
                Persist(candidate);
            }

            LogVerificationFailure(result);
            return result;
        }
    }

    public PinChangeResult ChangePin(string? currentPin, string newPin)
    {
        PinHasher.ValidatePin(newPin, _options);

        lock (_sync)
        {
            var current = Current;
            var now = Now();

            if (current.Pin is null)
            {
                var initial = new PinData
                {
                    Pin = PinHasher.Hash(newPin, _options.Iterations),
                };
                Persist(initial);
                _logger.LogInformation("PIN установлен.");
                return new PinChangeResult(
                    PinChangeStatus.Changed,
                    _options.MaxFailedAttempts,
                    RetryAfter: null);
            }

            var (candidate, verification) = _attemptEvaluator.Evaluate(current, currentPin, now);
            if (!verification.Succeeded)
            {
                if (candidate is not null)
                {
                    Persist(candidate);
                }

                LogVerificationFailure(verification);
                var status = verification.Status == PinVerificationStatus.LockedOut
                    ? PinChangeStatus.LockedOut
                    : PinChangeStatus.InvalidCurrentPin;
                return new PinChangeResult(status, verification.RemainingAttempts, verification.RetryAfter);
            }

            var updated = candidate ?? current.Clone();
            updated.Pin = PinHasher.Hash(newPin, _options.Iterations);
            updated.FailedAttempts = 0;
            updated.LockedUntilUtc = null;
            Persist(updated);
            _logger.LogInformation("PIN изменён.");
            return new PinChangeResult(
                PinChangeStatus.Changed,
                _options.MaxFailedAttempts,
                RetryAfter: null);
        }
    }

    private PinData Current =>
        _data ?? throw new InvalidOperationException("Данные PIN ещё не инициализированы.");

    private void Persist(PinData candidate)
    {
        // Сначала запись на диск: при ошибке состояние в памяти остаётся прежним.
        _store.Save(candidate);
        _data = candidate;
    }

    private void LogVerificationFailure(PinVerificationResult result)
    {
        switch (result.Status)
        {
            case PinVerificationStatus.Invalid:
                _logger.LogWarning(
                    "Неверный PIN: осталось попыток {RemainingAttempts}.",
                    result.RemainingAttempts);
                break;
            case PinVerificationStatus.LockedOut:
                _logger.LogWarning(
                    "PIN временно заблокирован: повтор через {RetryAfterSeconds} с.",
                    (int)Math.Ceiling((result.RetryAfter ?? TimeSpan.Zero).TotalSeconds));
                break;
        }
    }

    private DateTimeOffset Now() => _timeProvider.GetUtcNow();
}
