namespace TimeGuard.Core;

/// <summary>
/// Собственные правила приложения без учёта наследования от предков: статус,
/// наличие хотя бы одного совпавшего правила и эффективный режим наследования
/// для безлимитного правила.
/// </summary>
public sealed record AppOwnRuleDetails(
    AppStatus Status,
    bool HasExplicitRule,
    ChildInheritanceMode ChildInheritance);
