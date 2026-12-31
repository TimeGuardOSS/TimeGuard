namespace TimeGuard.Ipc.Contracts;

/// <summary>State of the latest update check.</summary>
public enum UpdateCheckStatus
{
    /// <summary>No check is running and no result is available yet.</summary>
    Idle,

    /// <summary>An update check is currently running.</summary>
    Checking,

    /// <summary>The installed version is up to date.</summary>
    UpToDate,

    /// <summary>A newer stable release is available.</summary>
    Available,

    /// <summary>The latest check failed; the previous result may still be available.</summary>
    Error,
}
