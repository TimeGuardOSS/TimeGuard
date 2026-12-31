namespace TimeGuard.App.Core.Services;

/// <summary>Downloads an update installer to the path selected by the file store.</summary>
public interface IUpdateDownloader
{
    Task DownloadAsync(
        UpdateDownloadRequest request,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken);
}
