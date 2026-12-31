namespace TimeGuard.Setup.Core.Logging;

/// <summary>Вид операции, для которой создаётся журнал.</summary>
public enum SetupLogKind
{
    Install,
    Uninstall,
}

/// <summary>Открытый журнал операции вместе с путём к файлу.</summary>
public sealed class SetupLogSession : IDisposable
{
    private readonly IDisposable? _owner;

    public SetupLogSession(ISetupLog log, string filePath, IDisposable? owner = null)
    {
        Log = log ?? throw new ArgumentNullException(nameof(log));
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = filePath;
        _owner = owner;
    }

    public ISetupLog Log { get; }

    public string FilePath { get; }

    public void Dispose() => _owner?.Dispose();
}

/// <summary>Создаёт журнал операции в одном из допустимых каталогов.</summary>
public interface ISetupLogFactory
{
    SetupLogSession Create(SetupLogKind kind);
}

/// <summary>
/// Создаёт файл вида install-yyyyMMdd-HHmmss.log (или uninstall-...). Пробует каталоги
/// по порядку: при ошибке доступа к TEMP журнал уходит в logs каталога данных.
/// </summary>
public sealed class FileSetupLogFactory : ISetupLogFactory
{
    private readonly IReadOnlyList<string> _candidateDirectories;
    private readonly TimeProvider _timeProvider;

    public FileSetupLogFactory(IReadOnlyList<string> candidateDirectories, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(candidateDirectories);
        if (candidateDirectories.Count == 0)
        {
            throw new ArgumentException("Нужен хотя бы один каталог для журнала.", nameof(candidateDirectories));
        }

        _candidateDirectories = candidateDirectories
            .Where(static directory => !string.IsNullOrWhiteSpace(directory))
            .ToList();
        if (_candidateDirectories.Count == 0)
        {
            throw new ArgumentException("Каталоги для журнала не могут быть пустыми.", nameof(candidateDirectories));
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public SetupLogSession Create(SetupLogKind kind)
    {
        var prefix = kind == SetupLogKind.Install ? "install" : "uninstall";
        var localNow = _timeProvider.GetLocalNow();
        var baseName = $"{prefix}-{localNow:yyyyMMdd-HHmmss}";
        var errors = new List<string>();

        foreach (var candidate in _candidateDirectories)
        {
            try
            {
                var directory = Path.GetFullPath(candidate);
                Directory.CreateDirectory(directory);

                for (var attempt = 0; attempt < 100; attempt++)
                {
                    var fileName = attempt == 0 ? $"{baseName}.log" : $"{baseName}-{attempt}.log";
                    var path = Path.Combine(directory, fileName);
                    if (File.Exists(path))
                    {
                        continue;
                    }

                    var log = new SetupLogFile(path, _timeProvider);
                    return new SetupLogSession(log, path, log);
                }

                errors.Add($"«{directory}»: не удалось подобрать свободное имя файла");
            }
            catch (Exception ex) when (ex is IOException
                                           or UnauthorizedAccessException
                                           or ArgumentException
                                           or NotSupportedException)
            {
                errors.Add($"«{candidate}»: {ex.Message}");
            }
        }

        throw new IOException(
            "Не удалось создать журнал установки. " + string.Join("; ", errors));
    }
}
