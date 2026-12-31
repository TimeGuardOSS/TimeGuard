namespace TimeGuard.Core;

/// <summary>
/// Чистые правила временных послаблений: «безлимит на сегодня» до смены логического дня
/// и «пауза контроля» на заданное число часов. Действует не более одного послабления;
/// новое заменяет предыдущее. Срок проверяется по локальному времени без обращений к ОС.
/// </summary>
public static class ControlOverrideRules
{
    public const int MaxPauseHours = 72;
    public const int MinPauseMinutes = 1;

    public static TimeSpan MaxPauseDuration => TimeSpan.FromHours(MaxPauseHours);

    public static DateTime GetBonusDayExpiry(DateOnly logicalDay, int resetHour)
    {
        LogicalDay.ValidateResetHour(resetHour);
        // Логический день заканчивается в час сброса следующего календарного дня.
        return logicalDay.ToDateTime(TimeOnly.MinValue).AddDays(1).AddHours(resetHour);
    }

    public static void ValidatePauseDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.FromMinutes(MinPauseMinutes) || duration > MaxPauseDuration)
        {
            throw new ArgumentOutOfRangeException(
                nameof(duration),
                duration,
                $"Пауза контроля должна быть от {MinPauseMinutes} минуты до {MaxPauseHours} часов.");
        }
    }

    public static void GrantBonusDay(TimeGuardState state, DateTime localNow, int resetHour)
    {
        ArgumentNullException.ThrowIfNull(state);
        var logicalDay = LogicalDay.GetLogicalDay(localNow, resetHour);
        var wallNow = DateTime.SpecifyKind(localNow, DateTimeKind.Unspecified);
        state.ControlOverride = ControlOverrideKind.BonusDay;
        state.ControlOverrideStartedLocal = wallNow;
        state.ControlOverrideExpiresLocal = GetBonusDayExpiry(logicalDay, resetHour);
        state.BonusDayGranted = true;
    }

    public static void GrantPause(TimeGuardState state, DateTime localNow, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidatePauseDuration(duration);
        var wallNow = DateTime.SpecifyKind(localNow, DateTimeKind.Unspecified);
        DateTime expires;
        try
        {
            expires = wallNow.Add(duration);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ArgumentOutOfRangeException(nameof(localNow), localNow, ex.Message);
        }

        state.ControlOverride = ControlOverrideKind.Pause;
        state.ControlOverrideStartedLocal = wallNow;
        state.ControlOverrideExpiresLocal = expires;
    }

    public static void Cancel(TimeGuardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Clear(state);
    }

    /// <summary>
    /// Снимает послабление, если его срок истёк. Возвращает true, если состояние изменилось.
    /// При переводе часов назад срок не продлевается относительно уже сохранённого значения.
    /// </summary>
    public static bool ExpireIfNeeded(TimeGuardState state, DateTime localNow)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ControlOverride == ControlOverrideKind.None
            || state.ControlOverrideExpiresLocal is not { } expires)
        {
            return false;
        }

        var wallNow = DateTime.SpecifyKind(localNow, DateTimeKind.Unspecified);
        if (wallNow < expires)
        {
            return false;
        }

        Clear(state);
        return true;
    }

    public static void Clear(TimeGuardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.ControlOverride = ControlOverrideKind.None;
        state.ControlOverrideStartedLocal = null;
        state.ControlOverrideExpiresLocal = null;
    }
}
