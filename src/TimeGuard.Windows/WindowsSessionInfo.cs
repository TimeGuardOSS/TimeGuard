namespace TimeGuard.Windows;

/// <summary>Сырые сведения о сессии Windows из WTSEnumerateSessions.</summary>
internal readonly record struct WindowsSessionInfo(
    int SessionId,
    string WinStationName,
    int State);
