namespace TimeGuard.App.Core.Services;

/// <summary>Starts the verified installer with the elevation required by the platform.</summary>
public interface IUpdateInstallerLauncher
{
    Task<OperationResult> LaunchAsync(
        string installerPath,
        CancellationToken cancellationToken = default);
}
