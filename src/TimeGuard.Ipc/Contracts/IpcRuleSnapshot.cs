using TimeGuard.Core;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Правило приложения в снимке настроек.</summary>
public sealed record IpcRuleSnapshot
{
    public string? Path { get; init; }

    public string? Sha256 { get; init; }

    public AppStatus Status { get; init; }

    public ChildInheritanceMode ChildInheritance { get; init; }
}
