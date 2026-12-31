namespace TimeGuard.Core;

/// <summary>Причина принудительного закрытия процесса.</summary>
public enum EnforcementReason
{
    /// <summary>Приложение запрещено правилами — закрывается всегда.</summary>
    ForbiddenApp = 0,

    /// <summary>Обычное приложение при исчерпанном дневном лимите.</summary>
    LimitExhausted = 1,
}
