using System.Text;

namespace TimeGuard.Service.Storage;

/// <summary>
/// Атомарная запись текстового файла: временный файл в том же каталоге,
/// сброс на диск и замена целевого файла. Временный файл удаляется при сбое.
/// </summary>
public static class AtomicFileWriter
{
    // JSON пишется в UTF-8 без BOM: BOM нужен только для логов, которые читают
    // инструментами Windows PowerShell 5.1. Другие потребители читают UTF-8 напрямую.
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static void WriteAllText(string path, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(content);

        var targetPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrEmpty(directory))
        {
            throw new ArgumentException("Путь к файлу должен содержать каталог.", nameof(path));
        }

        Directory.CreateDirectory(directory);

        var bytes = Utf8NoBom.GetBytes(content);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 4096,
                       FileOptions.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            // Замена в пределах одного каталога: на Windows использует MoveFileEx с
            // MOVEFILE_REPLACE_EXISTING, на Linux — rename. Целевой файл либо старый, либо новый.
            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            TryDeleteTempFile(tempPath);
            throw;
        }
    }

    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch (IOException)
        {
            // Исходная ошибка важнее, чем не убранный временный файл.
        }
        catch (UnauthorizedAccessException)
        {
            // То же самое для прав доступа.
        }
    }
}
