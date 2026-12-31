namespace TimeGuard.Agent;

/// <summary>Роль текущей интерактивной сессии для выбора режима доступа к настройкам.</summary>
public enum AgentSessionRole
{
    /// <summary>Обычный пользователь (ребёнок): настройки только с PIN.</summary>
    Child,

    /// <summary>Родитель-администратор: настройки доступны без PIN.</summary>
    ParentAdministrator,
}
