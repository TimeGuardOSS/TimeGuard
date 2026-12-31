using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace TimeGuard.Core;

/// <summary>
/// Parsed SHA256SUMS file in the common "hex checksum  filename" format.
/// Binary-mode markers ("*filename") and both space and tab separators are accepted.
/// </summary>
public sealed class Sha256ChecksumManifest
{
    private readonly IReadOnlyDictionary<string, string> _checksums;

    private Sha256ChecksumManifest(Dictionary<string, string> checksums)
    {
        _checksums = new ReadOnlyDictionary<string, string>(checksums);
    }

    public IReadOnlyDictionary<string, string> Checksums => _checksums;

    public static Sha256ChecksumManifest Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var checksums = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var normalizedContent = content.StartsWith('\uFEFF') ? content[1..] : content;
        var lineNumber = 0;
        foreach (var rawLine in normalizedContent.Split('\n'))
        {
            lineNumber++;
            var line = rawLine.TrimEnd('\r').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var separatorIndex = line.IndexOfAny([' ', '\t']);
            if (separatorIndex <= 0 || separatorIndex == line.Length - 1)
            {
                throw new FormatException(
                    $"Invalid SHA256SUMS entry on line {lineNumber}: expected a checksum and a file name.");
            }

            var hashToken = line[..separatorIndex];
            if (!Sha256Hash.TryNormalize(hashToken, out var normalizedHash))
            {
                throw new FormatException(
                    $"Invalid SHA-256 checksum in SHA256SUMS on line {lineNumber}.");
            }

            var fileName = line[(separatorIndex + 1)..].TrimStart();
            if (fileName.StartsWith('*'))
            {
                fileName = fileName[1..];
            }

            if (string.IsNullOrWhiteSpace(fileName))
            {
                throw new FormatException(
                    $"Missing file name in SHA256SUMS on line {lineNumber}.");
            }

            if (!checksums.TryAdd(fileName, normalizedHash))
            {
                throw new FormatException(
                    $"Duplicate SHA256SUMS entry for \"{fileName}\" on line {lineNumber}.");
            }
        }

        return new Sha256ChecksumManifest(checksums);
    }

    public bool TryGetHash(
        string? fileName,
        [NotNullWhen(true)] out string? sha256)
    {
        sha256 = null;
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        return _checksums.TryGetValue(fileName, out sha256);
    }
}
