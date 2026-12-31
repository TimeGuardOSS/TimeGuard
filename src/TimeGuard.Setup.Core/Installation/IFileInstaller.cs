namespace TimeGuard.Setup.Core.Installation;

/// <summary>Прогресс копирования файлов приложения в каталог установки.</summary>
public sealed record CopyProgress(long CopiedBytes, long TotalBytes, string CurrentFile)
{
    public double Fraction => TotalBytes <= 0 ? 0 : Math.Clamp((double)CopiedBytes / TotalBytes, 0, 1);
}

/// <summary>Файловые операции установщика (без Windows API, тестируются на Linux).</summary>
public interface IFileInstaller
{
    bool DirectoryExists(string path);

    bool FileExists(string path);

    void EnsureDirectory(string path);

    /// <summary>Удаляет существующий каталог установки (если он есть) и создаёт пустой.</summary>
    void PrepareInstallDirectory(string installDirectory);

    Task CopyDirectoryAsync(
        string sourceDirectory,
        string targetDirectory,
        IProgress<CopyProgress>? progress = null,
        CancellationToken cancellationToken = default);

    void VerifyRequiredFiles(string installDirectory, IReadOnlyList<string> requiredFileNames);

    void DeleteDirectory(string path);
}
