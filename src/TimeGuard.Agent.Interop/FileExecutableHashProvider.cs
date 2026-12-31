using System.Security;
using TimeGuard.Core;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// Читает исполняемый файл и считает SHA-256 через <see cref="Sha256Hash"/>.
/// Успешный хеш кешируется по полному пути и метаданным файла (размер и время
/// изменения), поэтому неизменный файл не перечитывается на каждом тике агента.
/// Ошибки доступа или чтения возвращаются как null: телеметрия уходит без хеша.
/// </summary>
internal sealed class FileExecutableHashProvider : IExecutableHashProvider
{
    private const int MaxCachedEntries = 32;

    private readonly object _sync = new();
    private readonly Dictionary<string, CacheEntry> _cache;
    private readonly Func<string, string> _computeHash;

    public FileExecutableHashProvider()
        : this(
            ExecutableFileHash.Compute,
            OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal)
    {
    }

    internal FileExecutableHashProvider(
        Func<string, string> computeHash,
        StringComparer? pathComparer = null)
    {
        _computeHash = computeHash ?? throw new ArgumentNullException(nameof(computeHash));
        _cache = new Dictionary<string, CacheEntry>(pathComparer ?? StringComparer.Ordinal);
    }

    public string? TryComputeSha256(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        string fullPath;
        FileStamp stamp;
        try
        {
            fullPath = Path.GetFullPath(executablePath);
            var info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                return null;
            }

            stamp = new FileStamp(info.Length, info.LastWriteTimeUtc);
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            return null;
        }

        lock (_sync)
        {
            if (_cache.TryGetValue(fullPath, out var entry) && entry.Stamp == stamp)
            {
                return entry.Hash;
            }
        }

        string hash;
        try
        {
            hash = _computeHash(fullPath);
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            return null;
        }

        lock (_sync)
        {
            if (_cache.Count >= MaxCachedEntries)
            {
                _cache.Clear();
            }

            _cache[fullPath] = new CacheEntry(stamp, hash);
        }

        return hash;
    }

    private static bool IsRecoverable(Exception exception) =>
        exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException
            or SecurityException;

    private readonly record struct FileStamp(long Length, DateTime LastWriteTimeUtc);

    private readonly record struct CacheEntry(FileStamp Stamp, string Hash);
}
