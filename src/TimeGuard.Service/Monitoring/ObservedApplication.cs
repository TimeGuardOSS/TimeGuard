namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Приложение, недавно наблюдавшееся службой в отслеживаемой сессии: запущенный
/// процесс или приложение на переднем плане по отчёту агента.
/// </summary>
public sealed record ObservedApplication(
    string Path,
    string? Sha256,
    bool IsRunning,
    DateTimeOffset LastSeenUtc,
    string? InheritedFromPath = null);
