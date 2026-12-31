using TimeGuard.Core;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Снимок заявки на дополнительное время для агента и UI (без SID и данных Telegram).</summary>
public sealed record IpcExtraTimeRequestSnapshot
{
    public string Id { get; init; } = string.Empty;

    public int Minutes { get; init; }

    public ExtraTimeRequestStatus Status { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTimeOffset ExpiresAtUtc { get; init; }

    public DateTimeOffset? DecidedAtUtc { get; init; }
}
