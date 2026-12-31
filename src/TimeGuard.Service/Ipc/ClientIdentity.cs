namespace TimeGuard.Service.Ipc;

/// <summary>
/// Идентичность клиента именованного канала, установленная сервером.
/// Используется для авторизации команд изменения настроек и выдачи времени.
/// </summary>
public sealed record ClientIdentity(
    string UserName,
    string? Sid,
    int? SessionId,
    bool IsAdministrator);
