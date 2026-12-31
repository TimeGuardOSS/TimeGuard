namespace TimeGuard.Core;

/// <summary>Release asset metadata needed to locate and download an update installer.</summary>
public sealed record UpdateReleaseAsset
{
    public required string Name { get; init; }

    public required string DownloadUrl { get; init; }

    public long SizeBytes { get; init; }
}
