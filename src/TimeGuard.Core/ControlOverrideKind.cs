namespace TimeGuard.Core;

/// <summary>Временное послабление контроля, выданное родителем.</summary>
public enum ControlOverrideKind
{
    /// <summary>Послабления нет, действуют обычные правила и лимит.</summary>
    None = 0,

    /// <summary>Безлимит на текущий логический день: дневной лимит не ограничивает.</summary>
    BonusDay = 1,

    /// <summary>Полная пауза контроля на ограниченное время.</summary>
    Pause = 2,
}
