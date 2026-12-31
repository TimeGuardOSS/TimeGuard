namespace TimeGuard.Service.Enforcement;

/// <summary>Зафиксированная попытка запуска запрещённого приложения в отслеживаемой сессии.</summary>
public sealed record ForbiddenLaunchAttempt(
    string ExecutablePath,
    int SessionId,
    int ProcessId,
    DateTimeOffset DetectedAtUtc);

/// <summary>Источник новых попыток запуска запрещённых приложений для уведомлений.</summary>
public interface IForbiddenLaunchSource
{
    /// <summary>Возвращает и очищает накопленные попытки с момента прошлого вызова.</summary>
    IReadOnlyList<ForbiddenLaunchAttempt> DrainForbiddenLaunchAttempts();
}
