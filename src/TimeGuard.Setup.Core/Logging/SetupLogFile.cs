using System.Text;

namespace TimeGuard.Setup.Core.Logging;

/// <summary>
/// Файловый журнал установщика: UTF-8 с BOM (для корректного чтения в Windows PowerShell 5.1
/// и Блокноте), одна строка на запись, потокобезопасная дозапись с немедленным сбросом.
/// </summary>
public sealed class SetupLogFile : ISetupLog, IDisposable
{
    private readonly object _sync = new();
    private readonly StreamWriter _writer;
    private readonly TimeProvider _timeProvider;
    private bool _disposed;

    public SetupLogFile(string filePath, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        FilePath = Path.GetFullPath(filePath);
        _timeProvider = timeProvider ?? TimeProvider.System;

        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var stream = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))
        {
            AutoFlush = true,
        };
    }

    public string FilePath { get; }

    public void Write(SetupLogLevel level, string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var timestamp = _timeProvider.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss.fff");
            var levelText = level switch
            {
                SetupLogLevel.Info => "INFO",
                SetupLogLevel.Warning => "WARN",
                SetupLogLevel.Error => "ERROR",
                _ => level.ToString().ToUpperInvariant(),
            };

            var normalized = message.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            foreach (var line in normalized.Split('\n'))
            {
                _writer.WriteLine($"[{timestamp}] [{levelText}] {line}");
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
            _writer.Dispose();
        }
    }
}
