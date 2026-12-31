using System.Globalization;
using System.Text;

namespace TimeGuard.Service.Logging;

/// <summary>
/// Потокобезопасно пишет строки лога в ежедневный файл &lt;prefix&gt;-yyyyMMdd.log.
/// Файл открывается в режиме добавления, при смене даты открывается новый файл.
/// Записи буферизуются и сбрасываются на диск не чаще заданного интервала (либо при
/// заполнении буфера и закрытии), старые файлы журнала очищаются по возрасту и
/// суммарному размеру. Ошибки ввода-вывода не скрываются — их обрабатывает провайдер.
/// </summary>
public sealed class LogFileWriter : IDisposable
{
    public const int DefaultRetentionDays = 14;
    public const long DefaultMaxTotalBytes = 50L * 1024 * 1024;
    public static readonly TimeSpan DefaultFlushInterval = TimeSpan.FromSeconds(2);

    // BOM в начале файла нужен, чтобы журнал корректно читался в Windows PowerShell 5.1,
    // Блокноте и других инструментах Windows; при повторном открытии файла BOM не дублируется.
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);

    private readonly object _sync = new();
    private readonly string _directory;
    private readonly string _filePrefix;
    private readonly TimeSpan _flushInterval;
    private readonly int _retentionDays;
    private readonly long _maxTotalBytes;
    private StreamWriter? _writer;
    private DateOnly _currentDate;
    private DateTimeOffset? _lastFlushTimestamp;
    private bool _disposed;

    public LogFileWriter(
        string directory,
        string filePrefix = "timeguard",
        TimeSpan? flushInterval = null,
        int retentionDays = DefaultRetentionDays,
        long maxTotalBytes = DefaultMaxTotalBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePrefix);

        _flushInterval = flushInterval ?? DefaultFlushInterval;
        if (_flushInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(flushInterval),
                _flushInterval,
                "Интервал сброса буфера должен быть положительным.");
        }

        if (retentionDays <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(retentionDays),
                retentionDays,
                "Срок хранения журналов должен быть положительным.");
        }

        if (maxTotalBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxTotalBytes),
                maxTotalBytes,
                "Предельный размер журналов должен быть положительным.");
        }

        _directory = Path.GetFullPath(directory);
        _filePrefix = filePrefix;
        _retentionDays = retentionDays;
        _maxTotalBytes = maxTotalBytes;
    }

    public string GetFilePath(DateTimeOffset timestamp)
    {
        var date = DateOnly.FromDateTime(timestamp.DateTime);
        return Path.Combine(_directory, BuildFileName(date));
    }

    public void Write(DateTimeOffset timestamp, string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var date = DateOnly.FromDateTime(timestamp.DateTime);
            EnsureWriter(date);

            try
            {
                _writer!.WriteLine(line);
                if (ShouldFlush(timestamp))
                {
                    _writer.Flush();
                    _lastFlushTimestamp = timestamp;
                }
            }
            catch
            {
                // Следующая запись попробует открыть файл заново.
                CloseWriter();
                throw;
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CloseWriter();
        }
    }

    private bool ShouldFlush(DateTimeOffset timestamp)
    {
        if (_lastFlushTimestamp is not { } last)
        {
            return true;
        }

        var elapsed = timestamp - last;
        return elapsed < TimeSpan.Zero || elapsed >= _flushInterval;
    }

    private void EnsureWriter(DateOnly date)
    {
        if (_writer is not null && _currentDate == date)
        {
            return;
        }

        CloseWriter();
        Directory.CreateDirectory(_directory);
        CleanupOldFiles(date);

        var path = Path.Combine(_directory, BuildFileName(date));
        var stream = new FileStream(
            path,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite,
            bufferSize: 4096,
            FileOptions.SequentialScan);
        _writer = new StreamWriter(stream, Utf8WithBom);
        _currentDate = date;
        _lastFlushTimestamp = null;
    }

    private void CloseWriter()
    {
        _writer?.Dispose();
        _writer = null;
        _lastFlushTimestamp = null;
    }

    private void CleanupOldFiles(DateOnly currentDate)
    {
        try
        {
            var files = new List<LogEntry>();
            foreach (var filePath in Directory.EnumerateFiles(_directory, "*.log"))
            {
                if (!TryParseLogDate(filePath, out var date))
                {
                    continue;
                }

                long length;
                try
                {
                    length = new FileInfo(filePath).Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                files.Add(new LogEntry(filePath, date, length));
            }

            var cutoff = currentDate.AddDays(-_retentionDays);
            var remaining = new List<LogEntry>(files.Count);
            long totalBytes = 0;
            foreach (var entry in files)
            {
                if (entry.Date < cutoff)
                {
                    TryDelete(entry.Path);
                    continue;
                }

                remaining.Add(entry);
                totalBytes += entry.Length;
            }

            if (totalBytes <= _maxTotalBytes)
            {
                return;
            }

            foreach (var entry in remaining
                         .OrderBy(item => item.Date)
                         .ThenBy(item => item.Path, StringComparer.Ordinal))
            {
                if (totalBytes <= _maxTotalBytes)
                {
                    break;
                }

                // Текущий дневной файл не удаляем: в него идёт запись.
                if (entry.Date >= currentDate)
                {
                    continue;
                }

                if (TryDelete(entry.Path))
                {
                    totalBytes -= entry.Length;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ошибка очистки журналов не должна мешать записи новых строк.
        }
    }

    private bool TryParseLogDate(string filePath, out DateOnly date)
    {
        date = default;
        var fileName = Path.GetFileName(filePath);
        var prefix = _filePrefix + "-";
        const string extension = ".log";
        if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var dateStart = prefix.Length;
        var dateLength = fileName.Length - prefix.Length - extension.Length;
        if (dateLength != 8)
        {
            return false;
        }

        var datePart = fileName.Substring(dateStart, dateLength);
        return DateOnly.TryParseExact(
            datePart,
            "yyyyMMdd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string BuildFileName(DateOnly date) =>
        $"{_filePrefix}-{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log";

    private readonly record struct LogEntry(string Path, DateOnly Date, long Length);
}
