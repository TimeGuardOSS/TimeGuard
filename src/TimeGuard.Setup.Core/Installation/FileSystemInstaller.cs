namespace TimeGuard.Setup.Core.Installation;

/// <summary>
/// Файловые операции установщика на основе обычного System.IO. Не использует Windows API
/// и работает как на Windows, так и в тестах на Linux.
/// </summary>
public sealed class FileSystemInstaller : IFileInstaller
{
    private const int BufferSize = 81920;

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool FileExists(string path) => File.Exists(path);

    public void EnsureDirectory(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Directory.CreateDirectory(path);
    }

    public void PrepareInstallDirectory(string installDirectory)
    {
        var fullPath = RequireDirectoryPath(installDirectory);
        if (Directory.Exists(fullPath))
        {
            // При обновлении файлы старой версии могут освобождаться не мгновенно
            // (завершение процесса службы, антивирус), поэтому повторяем удаление.
            DeleteExistingInstallDirectory(fullPath);
        }

        Directory.CreateDirectory(fullPath);
    }

    public async Task CopyDirectoryAsync(
        string sourceDirectory,
        string targetDirectory,
        IProgress<CopyProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var source = RequireDirectoryPath(sourceDirectory);
        var target = RequireDirectoryPath(targetDirectory);

        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException($"Не найден исходный каталог для копирования: «{source}».");
        }

        Directory.CreateDirectory(target);

        var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var totalBytes = files.Sum(static file => new FileInfo(file).Length);
        long copiedBytes = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relativePath = Path.GetRelativePath(source, file);
            var destinationPath = Path.Combine(target, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

            progress?.Report(new CopyProgress(copiedBytes, totalBytes, relativePath));

            await using (var sourceStream = new FileStream(
                             file,
                             FileMode.Open,
                             FileAccess.Read,
                             FileShare.Read,
                             BufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var destinationStream = new FileStream(
                             destinationPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             BufferSize,
                             useAsync: true))
            {
                var buffer = new byte[BufferSize];
                while (true)
                {
                    var read = await sourceStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await destinationStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    copiedBytes += read;
                    progress?.Report(new CopyProgress(copiedBytes, totalBytes, relativePath));
                }
            }
        }

        progress?.Report(new CopyProgress(totalBytes, totalBytes, string.Empty));
    }

    public void VerifyRequiredFiles(string installDirectory, IReadOnlyList<string> requiredFileNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        ArgumentNullException.ThrowIfNull(requiredFileNames);

        var missing = requiredFileNames
            .Where(fileName => !File.Exists(Path.Combine(installDirectory, fileName)))
            .ToList();

        if (missing.Count > 0)
        {
            throw new SetupOperationException(
                $"В каталоге «{installDirectory}» отсутствуют обязательные файлы: {string.Join(", ", missing)}.");
        }
    }

    public void DeleteDirectory(string path)
    {
        var fullPath = RequireDirectoryPath(path);
        var root = Path.GetPathRoot(fullPath);
        if (string.Equals(fullPath.TrimEnd(Path.DirectorySeparatorChar), root?.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Отказ удаления корневого каталога: «{fullPath}».");
        }

        if (Directory.Exists(fullPath))
        {
            Directory.Delete(fullPath, recursive: true);
        }
    }

    private static void DeleteExistingInstallDirectory(string fullPath)
    {
        const int maxAttempts = 20;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(fullPath, recursive: true);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < maxAttempts)
            {
                ClearReadOnlyAttributes(fullPath);
                Thread.Sleep(TimeSpan.FromSeconds(1));
            }
        }
    }

    private static void ClearReadOnlyAttributes(string directory)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var attributes = File.GetAttributes(file);
                    if ((attributes & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string RequireDirectoryPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.GetFullPath(path);
    }
}
