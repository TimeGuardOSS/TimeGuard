namespace TimeGuard.App.Core.Services;

/// <summary>Per-user storage for downloaded update installers and partial files.</summary>
public interface IUpdateFileStore
{
    string GetDownloadPath(UpdateDownloadRequest request);

    bool Exists(string filePath);

    void Delete(string filePath);
}
