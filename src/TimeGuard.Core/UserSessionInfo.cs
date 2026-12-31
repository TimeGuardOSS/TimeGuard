namespace TimeGuard.Core;

/// <summary>
/// Сведения о пользовательской сессии Windows без привязки к Windows API.
/// Заполняется слоем мониторинга службы.
/// </summary>
public sealed record UserSessionInfo(
    int SessionId,
    string UserName,
    bool IsAdministrator,
    bool IsInteractive,
    string? Sid = null);
