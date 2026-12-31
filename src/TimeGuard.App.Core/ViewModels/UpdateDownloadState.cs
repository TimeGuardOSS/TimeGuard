namespace TimeGuard.App.Core.ViewModels;

/// <summary>Local lifecycle of the update installer download and launch.</summary>
public enum UpdateDownloadState
{
    Idle,
    Downloading,
    Verifying,
    ReadyToInstall,
    Installing,
    Failed,
}
