namespace TimeGuard.Agent.Interop;

/// <summary>Учётная запись текущего пользователя по данным Windows API.</summary>
internal sealed record WindowsAccountInfo(
    string UserName,
    string? Sid,
    bool IsAdministrator);
