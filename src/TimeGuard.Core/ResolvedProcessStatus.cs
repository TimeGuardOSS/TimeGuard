namespace TimeGuard.Core;

/// <summary>
/// Эффективный статус процесса. Если статус унаследован от предка, <see cref="InheritedFromPath"/>
/// содержит нормализованный путь приложения-источника; для собственного статуса — null.
/// </summary>
public sealed record ResolvedProcessStatus(AppStatus Status, string? InheritedFromPath = null)
{
    public bool IsInherited => InheritedFromPath is not null;
}
