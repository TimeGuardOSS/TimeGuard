using TimeGuard.Core;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Наблюдаемое или недавно использованное приложение и его статус по правилам.</summary>
public sealed record IpcApplicationSnapshot
{
    public string Path { get; init; } = string.Empty;

    public string? Sha256 { get; init; }

    /// <summary>Статус по собственным правилам приложения, без наследования.</summary>
    public AppStatus Status { get; init; }

    /// <summary>Эффективный статус с учётом наследования от родительского приложения.</summary>
    public AppStatus EffectiveStatus { get; init; }

    /// <summary>Есть ли для приложения собственное правило (включая исключение Normal).</summary>
    public bool HasOwnRule { get; init; }

    /// <summary>Режим наследования собственного безлимитного правила; иначе None.</summary>
    public ChildInheritanceMode ChildInheritance { get; init; }

    /// <summary>Путь источника наследования, если эффективный статус унаследован.</summary>
    public string? InheritedFromPath { get; init; }

    public bool IsRunning { get; init; }

    /// <summary>Время последнего наблюдения; null для приложений, известных только по расходу.</summary>
    public DateTimeOffset? LastSeenUtc { get; init; }
}
