namespace TimeGuard.Core;

/// <summary>
/// Selects the highest stable release newer than the installed version. A missing
/// installer or checksum asset is reported through the optional fields for manual fallback.
/// </summary>
public static class UpdateReleaseSelector
{
    public const string ChecksumFileName = "SHA256SUMS";

    public const string InstallerFilePrefix = "TimeGuard-Setup-";

    public const string InstallerFileSuffix = "-win-x64.exe";

    public static string GetInstallerFileName(SemanticVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return $"{InstallerFilePrefix}{version}{InstallerFileSuffix}";
    }

    public static SelectedUpdateRelease? SelectLatest(
        IEnumerable<UpdateRelease> releases,
        SemanticVersion currentVersion)
    {
        ArgumentNullException.ThrowIfNull(releases);
        ArgumentNullException.ThrowIfNull(currentVersion);

        SelectedUpdateRelease? best = null;
        foreach (var release in releases)
        {
            if (release is null
                || release.IsDraft
                || release.IsPrerelease
                || !SemanticVersion.TryParse(release.Tag, out var version)
                || !version.IsStable
                || version.BuildMetadata is not null
                || version.CompareTo(currentVersion) <= 0)
            {
                continue;
            }

            if (best is not null && version.CompareTo(best.Version) <= 0)
            {
                continue;
            }

            var installerName = GetInstallerFileName(version);
            var assets = release.Assets ?? [];
            var installer = assets.FirstOrDefault(asset =>
                asset is not null
                && IsSecureDownloadUrl(asset.DownloadUrl)
                && string.Equals(asset.Name, installerName, StringComparison.OrdinalIgnoreCase));
            var checksumFile = installer is null
                ? null
                : assets.FirstOrDefault(asset =>
                    asset is not null
                    && IsSecureDownloadUrl(asset.DownloadUrl)
                    && string.Equals(asset.Name, ChecksumFileName, StringComparison.OrdinalIgnoreCase));

            best = new SelectedUpdateRelease
            {
                Release = release,
                Version = version,
                Installer = installer,
                ChecksumFile = checksumFile,
            };
        }

        return best;
    }

    private static bool IsSecureDownloadUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}
