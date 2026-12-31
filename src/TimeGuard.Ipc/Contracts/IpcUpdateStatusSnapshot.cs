namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Update state for the administrator settings UI. Contains only release metadata
/// and verified download instructions; no credentials or secrets are included.
/// </summary>
public sealed record IpcUpdateStatusSnapshot
{
    /// <summary>Installed service version in normalized form (for example "3.0.0").</summary>
    public string CurrentVersion { get; init; } = string.Empty;

    /// <summary>Latest stable release version known to the service, if any.</summary>
    public string? LatestVersion { get; init; }

    /// <summary>Current check state.</summary>
    public UpdateCheckStatus Status { get; init; }

    /// <summary>Whether the service checks for updates automatically once a day.</summary>
    public bool AutoCheckEnabled { get; init; } = true;

    /// <summary>Time of the last completed check in UTC.</summary>
    public DateTimeOffset? LastCheckedAtUtc { get; init; }

    /// <summary>Last check error without secrets, if the last check failed.</summary>
    public string? LastError { get; init; }

    /// <summary>Direct download URL for the selected installer, when available.</summary>
    public string? InstallerUrl { get; init; }

    /// <summary>Installer size in bytes, when reported by the release.</summary>
    public long? InstallerSizeBytes { get; init; }

    /// <summary>Expected installer SHA-256 in lowercase hex, when a checksum is available.</summary>
    public string? InstallerSha256 { get; init; }

    /// <summary>Release page URL used as a manual fallback when auto-download is unavailable.</summary>
    public string? ReleasePageUrl { get; init; }
}
