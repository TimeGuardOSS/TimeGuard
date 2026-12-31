namespace TimeGuard.Service.Security;

/// <summary>
/// Чистая проверка PIN и правил блокировки после неудачных попыток: срок действия
/// блокировки, сброс счётчика, сравнение хеша, увеличение попыток и расчёт нового
/// дедлайна. Не пишет на диск и не логирует — только возвращает кандидат состояния
/// и результат проверки.
/// </summary>
internal sealed class PinAttemptEvaluator
{
    private readonly PinOptions _options;

    public PinAttemptEvaluator(PinOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public (PinData? Candidate, PinVerificationResult Result) Evaluate(
        PinData current,
        string? pin,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (current.Pin is null)
        {
            return (null, new PinVerificationResult(
                PinVerificationStatus.NotConfigured,
                _options.MaxFailedAttempts,
                RetryAfter: null));
        }

        if (current.LockedUntilUtc is { } lockedUntil && lockedUntil > now)
        {
            return (null, new PinVerificationResult(
                PinVerificationStatus.LockedOut,
                RemainingAttempts: 0,
                RetryAfter: lockedUntil - now));
        }

        var candidate = current.Clone();
        var changed = false;
        if (candidate.LockedUntilUtc is not null && candidate.LockedUntilUtc <= now)
        {
            // Срок блокировки истёк — начинаем считать попытки заново.
            candidate.FailedAttempts = 0;
            candidate.LockedUntilUtc = null;
            changed = true;
        }

        if (PinHasher.Verify(candidate.Pin!, pin ?? string.Empty))
        {
            if (changed || candidate.FailedAttempts != 0)
            {
                candidate.FailedAttempts = 0;
                candidate.LockedUntilUtc = null;
                return (candidate, new PinVerificationResult(
                    PinVerificationStatus.Success,
                    _options.MaxFailedAttempts,
                    RetryAfter: null));
            }

            return (null, new PinVerificationResult(
                PinVerificationStatus.Success,
                _options.MaxFailedAttempts,
                RetryAfter: null));
        }

        candidate.FailedAttempts++;
        if (candidate.FailedAttempts >= _options.MaxFailedAttempts)
        {
            candidate.LockedUntilUtc = now + _options.LockoutDuration;
            return (candidate, new PinVerificationResult(
                PinVerificationStatus.LockedOut,
                RemainingAttempts: 0,
                RetryAfter: _options.LockoutDuration));
        }

        return (candidate, new PinVerificationResult(
            PinVerificationStatus.Invalid,
            _options.MaxFailedAttempts - candidate.FailedAttempts,
            RetryAfter: null));
    }
}
