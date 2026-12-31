namespace TimeGuard.Core;

/// <summary>
/// Stable release newer than the installed version with the installer asset selected.
/// The checksum asset is optional: without it an update can be offered but not auto-downloaded.
/// </summary>
public sealed record SelectedUpdateRelease
{
    public required UpdateRelease Release { get; init; }

    public required SemanticVersion Version { get; init; }

    public required UpdateReleaseAsset Installer { get; init; }

    public UpdateReleaseAsset? ChecksumFile { get; init; }
}
