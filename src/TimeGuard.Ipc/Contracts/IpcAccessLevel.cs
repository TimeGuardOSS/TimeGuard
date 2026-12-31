namespace TimeGuard.Ipc.Contracts;

/// <summary>Требуемый уровень доступа к IPC-команде.</summary>
public enum IpcAccessLevel
{
    /// <summary>Доступно любому опознанному локальному пользователю.</summary>
    Authenticated,

    /// <summary>Доступно администратору или пользователю с подтверждённым PIN.</summary>
    AdministratorOrPin,

    /// <summary>Доступно только администратору.</summary>
    Administrator,
}
