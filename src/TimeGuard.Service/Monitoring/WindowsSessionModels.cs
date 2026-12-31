namespace TimeGuard.Service.Monitoring;

/// <summary>Сырые сведения о сессии Windows из WTS API.</summary>
internal readonly record struct RawWindowsSession(
    int SessionId,
    string WinStationName,
    int State);

/// <summary>Учётная запись пользователя, вошедшего в сессию Windows.</summary>
internal sealed record WindowsSessionAccount(
    string UserName,
    string? Sid,
    bool IsAdministrator);
