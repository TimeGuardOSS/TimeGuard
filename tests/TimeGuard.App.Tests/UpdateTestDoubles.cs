using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Tests;

internal sealed class FakeUpdateDownloader : IUpdateDownloader
{
    public int Calls { get; private set; }

    public List<UpdateDownloadRequest> Requests { get; } = [];

    public List<string> Destinations { get; } = [];

    public Func<UpdateDownloadRequest, string, IProgress<UpdateDownloadProgress>?, CancellationToken, Task>? Handler { get; set; }

    public Task DownloadAsync(
        UpdateDownloadRequest request,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        Calls++;
        Requests.Add(request);
        Destinations.Add(destinationPath);
        return Handler is null
            ? Task.CompletedTask
            : Handler(request, destinationPath, progress, cancellationToken);
    }
}

internal sealed class FakeUpdateFileVerifier : IUpdateFileVerifier
{
    public int Calls { get; private set; }

    public List<(string Path, string ExpectedSha256)> Requests { get; } = [];

    public bool Result { get; set; } = true;

    public Func<string, string, CancellationToken, Task<bool>>? Handler { get; set; }

    public Task<bool> VerifyAsync(
        string filePath,
        string expectedSha256,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        Requests.Add((filePath, expectedSha256));
        return Handler is null
            ? Task.FromResult(Result)
            : Handler(filePath, expectedSha256, cancellationToken);
    }
}

internal sealed class FakeUpdateFileStore : IUpdateFileStore
{
    private int _nextPath;

    public string Root { get; set; } = "update-store";

    public HashSet<string> ExistingFiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> DeletedFiles { get; } = [];

    public string GetDownloadPath(UpdateDownloadRequest request)
    {
        var path = $"{Root}/{++_nextPath}/{request.FileName}";
        ExistingFiles.Add(path);
        return path;
    }

    public bool Exists(string filePath) => ExistingFiles.Contains(filePath);

    public void Delete(string filePath)
    {
        DeletedFiles.Add(filePath);
        ExistingFiles.Remove(filePath);
    }
}

internal sealed class FakeUpdateInstallerLauncher : IUpdateInstallerLauncher
{
    public int Calls { get; private set; }

    public List<string> Paths { get; } = [];

    public Func<string, CancellationToken, Task<OperationResult>>? Handler { get; set; }

    public Task<OperationResult> LaunchAsync(
        string installerPath,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        Paths.Add(installerPath);
        return Handler is null
            ? Task.FromResult(OperationResult.Ok())
            : Handler(installerPath, cancellationToken);
    }
}
