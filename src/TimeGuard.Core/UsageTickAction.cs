namespace TimeGuard.Core;

/// <summary>Действие, которое нужно выполнить по итогам одного тика мониторинга.</summary>
public enum UsageTickAction
{
    /// <summary>Не списывать время (пауза, безлимит или отсутствие учитываемого приложения).</summary>
    Pause = 0,

    /// <summary>Списать время с учитываемого обычного приложения.</summary>
    Consume = 1,

    /// <summary>Запущено запрещённое приложение — нужно принудительно закрыть.</summary>
    Enforce = 2,
}
