using System.Text.Json;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Запись манифеста payload: относительный путь, размер и SHA-256 файла.</summary>
public sealed record PayloadFileEntry
{
    public string Path { get; init; } = string.Empty;

    public long Size { get; init; }

    public string Sha256 { get; init; } = string.Empty;

    public void Validate()
    {
        if (!PayloadManifest.IsSafeRelativePath(Path))
        {
            throw new InvalidDataException($"Недопустимый путь файла в манифесте payload: «{Path}».");
        }

        if (Size < 0)
        {
            throw new InvalidDataException($"Отрицательный размер файла в манифесте payload: «{Path}».");
        }

        if (!PayloadManifest.IsSha256Hex(Sha256))
        {
            throw new InvalidDataException($"Некорректный SHA-256 в манифесте payload: «{Path}».");
        }
    }
}

/// <summary>
/// Манифест встроенного payload установщика. Позволяет проверить целостность файлов
/// до копирования в Program Files.
/// </summary>
public sealed class PayloadManifest
{
    public string Version { get; init; } = string.Empty;

    public IReadOnlyList<PayloadFileEntry> Files { get; init; } = [];

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Version))
        {
            throw new InvalidDataException("В манифесте payload не указана версия.");
        }

        if (Files is null || Files.Count == 0)
        {
            throw new InvalidDataException("Манифест payload не содержит файлов.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Files)
        {
            if (file is null)
            {
                throw new InvalidDataException("Манифест payload содержит пустую запись файла.");
            }

            file.Validate();
            if (!seen.Add(file.Path))
            {
                throw new InvalidDataException($"Дублирующийся путь в манифесте payload: «{file.Path}».");
            }
        }
    }

    public long TotalBytes => Files.Sum(static file => file.Size);

    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.StartsWith('\\'))
        {
            return false;
        }

        if (path.Contains(':'))
        {
            return false;
        }

        var segments = path.Replace('\\', '/').Split('/');
        return segments.All(static segment =>
            segment.Length > 0
            && segment is not "." and not "..");
    }

    public static bool IsSha256Hex(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 64)
        {
            return false;
        }

        foreach (var character in value)
        {
            var isHex = character is >= '0' and <= '9'
                or >= 'a' and <= 'f'
                or >= 'A' and <= 'F';
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Сериализация манифеста payload (camelCase JSON).</summary>
public static class PayloadManifestJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public static string Serialize(PayloadManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        manifest.Validate();
        return JsonSerializer.Serialize(manifest, Options);
    }

    public static PayloadManifest Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        PayloadManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<PayloadManifest>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Не удалось разобрать манифест payload: некорректный JSON.", ex);
        }

        if (manifest is null)
        {
            throw new InvalidDataException("Не удалось разобрать манифест payload: пустой документ.");
        }

        manifest.Validate();
        return manifest;
    }
}
