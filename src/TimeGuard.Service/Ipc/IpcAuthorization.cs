using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Правила доступа к IPC-командам. Неопознанный клиент (нет SID) не получает ничего;
/// статус доступен любому опознанному локальному пользователю; изменение настроек и
/// выдача времени — администратору либо пользователю с подтверждённым PIN; смена PIN —
/// только администратору. Проверка PIN и ограничение попыток выполняются в роутере.
/// </summary>
public static class IpcAuthorization
{
    public static bool IsAuthenticated(ClientIdentity? identity) =>
        identity is not null && !string.IsNullOrWhiteSpace(identity.Sid);

    public static bool CanExecute(ClientIdentity identity, IpcRequest request, bool pinVerified = false)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAuthenticated(identity))
        {
            return false;
        }

        return request.AccessLevel switch
        {
            IpcAccessLevel.Authenticated => true,
            IpcAccessLevel.AdministratorOrPin => identity.IsAdministrator || pinVerified,
            IpcAccessLevel.Administrator => identity.IsAdministrator,
            _ => false,
        };
    }

    /// <summary>
    /// Доступ к заявке на дополнительное время: создатель заявки (по SID) или администратор.
    /// Используется обработчиком статуса заявки; неопознанный клиент доступа не получает.
    /// </summary>
    public static bool CanAccessExtraTimeRequest(ClientIdentity? identity, string? requesterSid)
    {
        if (!IsAuthenticated(identity) || string.IsNullOrWhiteSpace(requesterSid))
        {
            return false;
        }

        return identity!.IsAdministrator
            || string.Equals(identity.Sid, requesterSid, StringComparison.OrdinalIgnoreCase);
    }
}
