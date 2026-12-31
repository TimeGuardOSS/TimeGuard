using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>
/// Распаковывает встроенный zip-payload установщика: manifest.json и каталог app/.
/// Проверяет безопасность путей, полноту набора файлов, размеры и SHA-256.
/// </summary>
public sealed class ZipPayloadExtractor : IPayloadExtractor
{
    private const int BufferSize = 81920;

    public async Task<ExtractedPayload> ExtractAsync(
        Stream payload,
        string workspaceDirectory,
        IProgress<PayloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceDirectory);

        var workspace = Path.GetFullPath(workspaceDirectory);
        var appDirectory = Path.Combine(workspace, SetupConstants.AppDirectoryInPayload);
        Directory.CreateDirectory(appDirectory);

        using var archive = new ZipArchive(payload, ZipArchiveMode.Read, leaveOpen: false);

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                continue;
            }

            if (!entries.TryAdd(NormalizeEntryName(entry.FullName), entry))
            {
                throw new InvalidDataException($"Повторяющаяся запись в payload: «{entry.FullName}».");
            }
        }

        if (!entries.TryGetValue(SetupConstants.ManifestFileName, out var manifestEntry))
        {
            throw new InvalidDataException("В payload отсутствует manifest.json.");
        }

        var manifestJson = await ReadEntryTextAsync(manifestEntry, cancellationToken).ConfigureAwait(false);
        var manifest = PayloadManifestJson.Deserialize(manifestJson);

        var expectedEntries = new Dictionary<string, PayloadFileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            var entryName = $"{SetupConstants.AppDirectoryInPayload}/{file.Path.Replace('\\', '/')}";
            expectedEntries[entryName] = file;
        }

        foreach (var entryName in entries.Keys)
        {
            if (string.Equals(entryName, SetupConstants.ManifestFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!expectedEntries.ContainsKey(entryName))
            {
                throw new InvalidDataException($"Payload содержит файл, отсутствующий в манифесте: «{entryName}».");
            }
        }

        var totalBytes = manifest.TotalBytes;
        long processedBytes = 0;
        var orderedFiles = manifest.Files
            .OrderBy(static file => file.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var file in orderedFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entryName = $"{SetupConstants.AppDirectoryInPayload}/{file.Path.Replace('\\', '/')}";
            if (!entries.TryGetValue(entryName, out var entry))
            {
                throw new InvalidDataException($"В payload отсутствует файл из манифеста: «{file.Path}».");
            }

            var targetPath = ResolveSafeTargetPath(appDirectory, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

            progress?.Report(new PayloadProgress(processedBytes, totalBytes, file.Path));

            await using (var source = entry.Open())
            await using (var destination = new FileStream(
                             targetPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             BufferSize,
                             useAsync: true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[BufferSize];
                long fileBytes = 0;
                while (true)
                {
                    var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    hash.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    fileBytes += read;
                    processedBytes += read;
                    progress?.Report(new PayloadProgress(processedBytes, totalBytes, file.Path));
                }

                if (fileBytes != file.Size)
                {
                    throw new InvalidDataException(
                        $"Размер файла «{file.Path}» не совпадает с манифестом payload (ожидалось {file.Size}, получено {fileBytes}).");
                }

                var actualHash = Convert.ToHexString(hash.GetHashAndReset());
                if (!string.Equals(actualHash, file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"Контрольная сумма файла «{file.Path}» не совпадает с манифестом payload.");
                }
            }
        }

        progress?.Report(new PayloadProgress(totalBytes, totalBytes, string.Empty));
        return new ExtractedPayload(appDirectory, manifest);
    }

    private static string NormalizeEntryName(string fullName)
    {
        if (!PayloadManifest.IsSafeRelativePath(fullName))
        {
            throw new InvalidDataException($"Недопустимый путь записи в payload: «{fullName}».");
        }

        return fullName.Replace('\\', '/');
    }

    private static string ResolveSafeTargetPath(string rootDirectory, string relativePath)
    {
        if (!PayloadManifest.IsSafeRelativePath(relativePath))
        {
            throw new InvalidDataException($"Недопустимый путь файла payload: «{relativePath}».");
        }

        var relative = relativePath.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar);
        var target = Path.GetFullPath(Path.Combine(rootDirectory, relative));
        var rootWithSeparator = Path.GetFullPath(rootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        if (!target.StartsWith(rootWithSeparator, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Путь файла payload выходит за пределы каталога установки: «{relativePath}».");
        }

        return target;
    }

    private static async Task<string> ReadEntryTextAsync(
        ZipArchiveEntry entry,
        CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }
}
