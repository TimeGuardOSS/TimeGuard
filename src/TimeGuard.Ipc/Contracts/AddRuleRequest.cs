using TimeGuard.Core;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Добавить правило приложения по пути и/или SHA-256.</summary>
public sealed record AddRuleRequest : PinProtectedRequest
{
    public string? Path { get; init; }

    public string? Sha256 { get; init; }

    public required AppStatus Status { get; init; }

    /// <summary>
    /// Режим наследования статуса «безлимит» дочерними процессами. Старые клиенты
    /// без поля получают <see cref="ChildInheritanceMode.None"/>.
    /// </summary>
    public ChildInheritanceMode ChildInheritance { get; init; } = ChildInheritanceMode.None;
}
