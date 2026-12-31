namespace TimeGuard.Core;

/// <summary>
/// Stable release newer than the installed version. The installer and checksum assets are
/// optional: without them an update can be offered for manual installation from the release
/// page, but it must not be auto-downloaded.
/// </summary>
public sealed record SelectedUpdateRelease
{
    public required UpdateRelease Release { get; init; }

    public required SemanticVersion Version { get; init; }

    public UpdateReleaseAsset? Installer { get; init; }

    public UpdateReleaseAsset? ChecksumFile { get; init; }
}
