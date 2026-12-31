namespace TimeGuard.App.Core.Services;

/// <summary>Режим запуска приложения TimeGuard.</summary>
public enum AppStartupMode
{
    /// <summary>Обычный запуск: агент в системном трее.</summary>
    Agent,

    /// <summary>Открыть окно настроек и завершиться после его закрытия.</summary>
    Settings,
}
