using TimeGuard.Core;

namespace TimeGuard.Service.Updates;

/// <summary>
/// Result of looking up the latest stable release: the selected update (if any) and the
/// normalized SHA-256 of its installer when a valid checksum entry is available.
/// </summary>
public sealed record UpdateReleaseLookup
{
    public UpdateReleaseLookup()
    {
    }

    public UpdateReleaseLookup(SelectedUpdateRelease? selected, string? installerSha256)
    {
        Selected = selected;
        InstallerSha256 = installerSha256;
    }

    public SelectedUpdateRelease? Selected { get; init; }

    public string? InstallerSha256 { get; init; }
}

/// <summary>Network source of update release metadata.</summary>
public interface IUpdateReleaseClient
{
    Task<UpdateReleaseLookup> GetLatestAsync(
        SemanticVersion currentVersion,
        CancellationToken cancellationToken);
}
