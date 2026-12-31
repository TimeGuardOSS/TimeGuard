namespace TimeGuard.Setup.Core.Installation;

/// <summary>Запрос на установку TimeGuard из встроенного payload.</summary>
public sealed record InstallRequest(
    string Version,
    string? Pin,
    bool CreateDesktopShortcut);

/// <summary>Итог установки.</summary>
public sealed record InstallResult(
    bool Succeeded,
    string? ErrorMessage,
    bool PinRequested,
    bool PinSet,
    string? PinMessage,
    bool RollbackAttempted);

/// <summary>Запрос на удаление TimeGuard.</summary>
public sealed record UninstallRequest(bool RemoveData);

/// <summary>Итог удаления.</summary>
public sealed record UninstallResult(bool Succeeded, string? ErrorMessage);
