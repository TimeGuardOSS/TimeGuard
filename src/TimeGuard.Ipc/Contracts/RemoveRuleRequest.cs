using TimeGuard.Core;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Удалить правило приложения по пути и/или SHA-256 (и статусу, если задан).</summary>
public sealed record RemoveRuleRequest : PinProtectedRequest
{
    public string? Path { get; init; }

    public string? Sha256 { get; init; }

    public AppStatus? Status { get; init; }
}
