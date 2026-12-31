namespace TimeGuard.App.Core.Services;

/// <summary>Validated update installer download parameters passed from the view model.</summary>
public sealed record UpdateDownloadRequest(
    string Version,
    string FileName,
    string Url,
    string Sha256,
    long? SizeBytes);
