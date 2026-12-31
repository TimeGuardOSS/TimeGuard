using System.Security.Cryptography;
using System.IO.Compression;
using TimeGuard.Setup.Core.Installation;

namespace TimeGuard.Packaging;

/// <summary>
/// Сборка встроенного payload установщика и обычных zip-архивов без внешних утилит,
/// чтобы сборка работала на Linux и Windows одним набором команд dotnet.
/// </summary>
public static class Program
{
    private const int BufferSize = 81920;

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                throw new ArgumentException(Usage);
            }

            switch (args[0])
            {
                case "payload":
                    RunPayload(args[1..]);
                    return 0;
                case "archive":
                    RunArchive(args[1..]);
                    return 0;
                default:
                    throw new ArgumentException($"Неизвестная команда «{args[0]}». {Usage}");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Ошибка упаковки: {ex.Message}");
            return 1;
        }
    }

    public const string Usage =
        "TimeGuard.Packaging payload --app <каталог> --version <версия> --output <payload.zip>\n" +
        "TimeGuard.Packaging archive --source <каталог> --output <архив.zip>";

    private static void RunPayload(string[] args)
    {
        var options = ParseOptions(args, ["--app", "--version", "--output"]);
        var appDirectory = Path.GetFullPath(options["--app"]);
        var version = options["--version"];
        var outputPath = Path.GetFullPath(options["--output"]);

        if (string.IsNullOrWhiteSpace(version))
        {
            throw new ArgumentException("Версия payload не может быть пустой.");
        }

        if (!Directory.Exists(appDirectory))
        {
            throw new DirectoryNotFoundException($"Каталог приложения не найден: {appDirectory}");
        }

        var files = Directory
            .EnumerateFiles(appDirectory, "*", SearchOption.AllDirectories)
            .Select(path => (FullPath: path, RelativePath: Path.GetRelativePath(appDirectory, path).Replace('\\', '/')))
            .OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count == 0)
        {
            throw new InvalidDataException($"Каталог приложения пуст: {appDirectory}");
        }

        var manifestFiles = new List<PayloadFileEntry>(files.Count);
        foreach (var (fullPath, relativePath) in files)
        {
            var info = new FileInfo(fullPath);
            manifestFiles.Add(new PayloadFileEntry
            {
                Path = relativePath,
                Size = info.Length,
                Sha256 = ComputeSha256(fullPath),
            });
        }

        var manifest = new PayloadManifest
        {
            Version = version,
            Files = manifestFiles,
        };
        var manifestJson = PayloadManifestJson.Serialize(manifest);

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using var output = CreateArchive(outputPath);
        using (var manifestStream = output.CreateEntry(SetupConstants.ManifestFileName).Open())
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(manifestJson);
            manifestStream.Write(bytes);
        }

        foreach (var (fullPath, relativePath) in files)
        {
            var entryName = $"{SetupConstants.AppDirectoryInPayload}/{relativePath}";
            var entry = output.CreateEntry(entryName, CompressionLevel.Optimal);
            using var destination = entry.Open();
            using var source = File.OpenRead(fullPath);
            source.CopyTo(destination, BufferSize);
        }

        Console.WriteLine($"Payload создан: {outputPath} ({manifest.Files.Count} файлов, {manifest.TotalBytes} байт).");
    }

    private static void RunArchive(string[] args)
    {
        var options = ParseOptions(args, ["--source", "--output"]);
        var sourceDirectory = Path.GetFullPath(options["--source"]);
        var outputPath = Path.GetFullPath(options["--output"]);

        if (!Directory.Exists(sourceDirectory))
        {
            throw new DirectoryNotFoundException($"Каталог для архива не найден: {sourceDirectory}");
        }

        var files = Directory
            .EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories)
            .Select(path => (FullPath: path, RelativePath: Path.GetRelativePath(sourceDirectory, path).Replace('\\', '/')))
            .OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using var archive = CreateArchive(outputPath);
        foreach (var (fullPath, relativePath) in files)
        {
            var entry = archive.CreateEntry(relativePath, CompressionLevel.Optimal);
            using var destination = entry.Open();
            using var source = File.OpenRead(fullPath);
            source.CopyTo(destination, BufferSize);
        }

        Console.WriteLine($"Архив создан: {outputPath} ({files.Count} файлов).");
    }

    private static ZipArchive CreateArchive(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return new ZipArchive(new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None), ZipArchiveMode.Create);
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static Dictionary<string, string> ParseOptions(string[] args, IReadOnlyList<string> required)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            var name = args[index];
            if (!required.Contains(name, StringComparer.Ordinal))
            {
                throw new ArgumentException($"Неизвестный параметр «{name}». {Usage}");
            }

            if (index + 1 >= args.Length)
            {
                throw new ArgumentException($"Параметр «{name}» требует значения. {Usage}");
            }

            result[name] = args[++index];
        }

        foreach (var name in required)
        {
            if (!result.ContainsKey(name) || string.IsNullOrWhiteSpace(result[name]))
            {
                throw new ArgumentException($"Не указан обязательный параметр «{name}». {Usage}");
            }
        }

        return result;
    }
}
