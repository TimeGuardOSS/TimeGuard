using TimeGuard.Core;

namespace TimeGuard.Service.Updates;

/// <summary>
/// Persisted result of the daily update check. Contains only public release metadata
/// and never stores credentials or secrets.
/// </summary>
public sealed class UpdateState
{
    public const int MaxLastErrorLength = 1024;

    /// <summary>Time (UTC) of the last completed check attempt, successful or not.</summary>
    public DateTimeOffset? LastCheckedAtUtc { get; set; }

    /// <summary>Time (UTC) of the last successful check.</summary>
    public DateTimeOffset? LastSuccessfulCheckAtUtc { get; set; }

    /// <summary>Time (UTC) of the last failed check.</summary>
    public DateTimeOffset? LastErrorAtUtc { get; set; }

    /// <summary>Latest version known from the last successful check.</summary>
    public string? LatestVersion { get; set; }

    public string? InstallerUrl { get; set; }

    public long? InstallerSizeBytes { get; set; }

    /// <summary>Expected installer SHA-256 in lowercase hexadecimal form.</summary>
    public string? InstallerSha256 { get; set; }

    public string? ReleasePageUrl { get; set; }

    public string? LastError { get; set; }

    public UpdateState Clone()
    {
        return new UpdateState
        {
            LastCheckedAtUtc = LastCheckedAtUtc,
            LastSuccessfulCheckAtUtc = LastSuccessfulCheckAtUtc,
            LastErrorAtUtc = LastErrorAtUtc,
            LatestVersion = LatestVersion,
            InstallerUrl = InstallerUrl,
            InstallerSizeBytes = InstallerSizeBytes,
            InstallerSha256 = InstallerSha256,
            ReleasePageUrl = ReleasePageUrl,
            LastError = LastError,
        };
    }

    public void Validate()
    {
        if (LatestVersion is not null && !SemanticVersion.TryParse(LatestVersion, out _))
        {
            throw new InvalidDataException("The update state contains an invalid latest version.");
        }

        if (InstallerSha256 is not null
            && !Sha256Hash.TryNormalize(InstallerSha256, out _))
        {
            throw new InvalidDataException(
                "The update state contains an invalid installer SHA-256 checksum.");
        }

        if (InstallerSizeBytes is < 0)
        {
            throw new InvalidDataException("The update state contains a negative installer size.");
        }

        ValidateHttpsUrl(InstallerUrl, nameof(InstallerUrl));
        ValidateHttpsUrl(ReleasePageUrl, nameof(ReleasePageUrl));

        if (LastError is not null
            && (string.IsNullOrWhiteSpace(LastError) || LastError.Length > MaxLastErrorLength))
        {
            throw new InvalidDataException(
                "The update state contains an invalid last error description.");
        }
    }

    private static void ValidateHttpsUrl(string? value, string fieldName)
    {
        if (value is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value)
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidDataException(
                $"The update state contains an invalid {fieldName} URL.");
        }
    }
}
