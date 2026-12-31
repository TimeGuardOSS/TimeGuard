using System;
using System.IO;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Services;

/// <summary>Stores downloaded update installers under %LOCALAPPDATA%\TimeGuard\Updates.</summary>
public sealed class WindowsUpdateFileStore : IUpdateFileStore
{
    private const string FolderName = "TimeGuard";
    private const string UpdatesFolderName = "Updates";

    private readonly string _root;

    public WindowsUpdateFileStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            FolderName,
            UpdatesFolderName))
    {
    }

    internal WindowsUpdateFileStore(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("The updates directory is not available.", nameof(root));
        }

        _root = Path.GetFullPath(root);
    }

    public string RootDirectory => _root;

    public string GetDownloadPath(UpdateDownloadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var fileName = Path.GetFileName(request.FileName);
        if (string.IsNullOrWhiteSpace(fileName)
            || !string.Equals(fileName, request.FileName, StringComparison.Ordinal)
            || fileName is "." or ".."
            || fileName.EndsWith('.') || fileName.EndsWith(' ')
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || IsReservedDeviceName(fileName))
        {
            throw new InvalidOperationException("The update installer file name is invalid.");
        }

        Directory.CreateDirectory(_root);
        var destination = Path.GetFullPath(Path.Combine(_root, fileName));
        var rootPrefix = _root.EndsWith(Path.DirectorySeparatorChar)
            ? _root
            : _root + Path.DirectorySeparatorChar;
        if (!destination.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The update installer path escapes the updates directory.");
        }

        CleanupOldDownloads(destination);
        return destination;
    }

    public bool Exists(string filePath) => File.Exists(filePath);

    public void Delete(string filePath)
    {
        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            File.Delete(filePath);
        }
    }

    private static bool IsReservedDeviceName(string fileName)
    {
        var baseName = fileName.Split('.')[0];
        if (baseName.Length == 0)
        {
            return false;
        }

        if (baseName.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("NUL", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (baseName.Length == 4
            && (baseName.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || baseName.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
            && baseName[3] is >= '1' and <= '9')
        {
            return true;
        }

        return false;
    }

    public void CleanupOldDownloads(string? keepPath = null)
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        var keepFullPath = string.IsNullOrWhiteSpace(keepPath)
            ? null
            : Path.GetFullPath(keepPath);
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root))
            {
                if (keepFullPath is not null
                    && string.Equals(Path.GetFullPath(file), keepFullPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A locked old download must not prevent a new update attempt.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cleanup is best-effort and must not prevent opening settings.
        }
    }
}
