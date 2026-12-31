namespace TimeGuard.Core;

/// <summary>Release metadata independent of the network source that produced it.</summary>
public sealed record UpdateRelease
{
    public required string Tag { get; init; }

    public bool IsDraft { get; init; }

    public bool IsPrerelease { get; init; }

    public DateTimeOffset? PublishedAtUtc { get; init; }

    public string? PageUrl { get; init; }

    public List<UpdateReleaseAsset> Assets { get; init; } = [];
}
