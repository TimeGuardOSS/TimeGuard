namespace TimeGuard.App.Core.Services;

internal sealed class UnavailableUpdateDownloader : IUpdateDownloader
{
    public Task DownloadAsync(
        UpdateDownloadRequest request,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("Update downloads are unavailable.");
}

internal sealed class UnavailableUpdateFileVerifier : IUpdateFileVerifier
{
    public Task<bool> VerifyAsync(
        string filePath,
        string expectedSha256,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Update file verification is unavailable.");
}

internal sealed class UnavailableUpdateFileStore : IUpdateFileStore
{
    public string GetDownloadPath(UpdateDownloadRequest request) =>
        throw new NotSupportedException("Update file storage is unavailable.");

    public bool Exists(string filePath) => false;

    public void Delete(string filePath)
    {
    }
}

internal sealed class UnavailableUpdateInstallerLauncher : IUpdateInstallerLauncher
{
    public Task<OperationResult> LaunchAsync(
        string installerPath,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Fail("Starting the update installer is unavailable."));
}
