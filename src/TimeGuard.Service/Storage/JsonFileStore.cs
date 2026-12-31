using System.Globalization;
using System.Text.Json;

namespace TimeGuard.Service.Storage;

/// <summary>
/// Потокобезопасное JSON-хранилище одного файла: загрузка с проверкой, создание значения
/// по умолчанию при отсутствии файла, атомарная запись и восстановление повреждённого
/// или нечитаемого файла с резервной копией. Сериализация и валидация делегируются
/// вызывающему коду (TimeGuardJson).
/// </summary>
public sealed class JsonFileStore<T>
    where T : class
{
    private readonly object _sync = new();
    private readonly string _filePath;
    private readonly Func<T, string> _serialize;
    private readonly Func<string, T> _deserialize;

    public JsonFileStore(string filePath, Func<T, string> serialize, Func<string, T> deserialize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(serialize);
        ArgumentNullException.ThrowIfNull(deserialize);

        _filePath = Path.GetFullPath(filePath);
        _serialize = serialize;
        _deserialize = deserialize;
    }

    public string FilePath => _filePath;

    /// <summary>
    /// Загружает значение из файла. При отсутствии файла создаёт значение по умолчанию.
    /// При повреждённом содержимом или ошибке чтения/записи сохраняет резервную копию
    /// исходного файла (если возможно) и возвращает значение по умолчанию, не прерывая
    /// запуск службы. Сведения о восстановлении возвращаются в <see cref="StorageLoadResult{T}.Recovery"/>.
    /// </summary>
    public StorageLoadResult<T> LoadOrCreate(Func<T> createDefault)
    {
        ArgumentNullException.ThrowIfNull(createDefault);

        lock (_sync)
        {
            if (!File.Exists(_filePath))
            {
                var created = createDefault();
                try
                {
                    SaveCore(created);
                    return new StorageLoadResult<T>(created, WasCreated: true);
                }
                catch (Exception ex) when (IsIoError(ex))
                {
                    return new StorageLoadResult<T>(
                        created,
                        WasCreated: true,
                        new StorageRecovery(
                            _filePath,
                            BackupPath: null,
                            ex,
                            DefaultPersisted: false,
                            PersistError: ex));
                }
            }

            try
            {
                var json = File.ReadAllText(_filePath);
                return new StorageLoadResult<T>(_deserialize(json), WasCreated: false);
            }
            catch (Exception ex) when (IsLoadFailure(ex))
            {
                return RecoverFromFailure(createDefault, ex);
            }
        }
    }

    public void Save(T value)
    {
        ArgumentNullException.ThrowIfNull(value);

        lock (_sync)
        {
            SaveCore(value);
        }
    }

    private StorageLoadResult<T> RecoverFromFailure(Func<T> createDefault, Exception loadError)
    {
        var backupPath = TryCreateCorruptBackup();
        var replacement = createDefault();

        if (backupPath is null)
        {
            // Без резервной копии исходный файл не перезаписываем, чтобы не потерять данные.
            return new StorageLoadResult<T>(
                replacement,
                WasCreated: false,
                new StorageRecovery(_filePath, BackupPath: null, loadError, DefaultPersisted: false));
        }

        try
        {
            SaveCore(replacement);
            return new StorageLoadResult<T>(
                replacement,
                WasCreated: false,
                new StorageRecovery(_filePath, backupPath, loadError, DefaultPersisted: true));
        }
        catch (Exception ex) when (IsIoError(ex))
        {
            return new StorageLoadResult<T>(
                replacement,
                WasCreated: false,
                new StorageRecovery(
                    _filePath,
                    backupPath,
                    loadError,
                    DefaultPersisted: false,
                    PersistError: ex));
        }
    }

    private void SaveCore(T value)
    {
        // Сначала сериализация и валидация: при ошибке существующий файл не трогаем.
        var json = _serialize(value);
        AtomicFileWriter.WriteAllText(_filePath, json);
    }

    private static bool IsLoadFailure(Exception exception) =>
        exception is JsonException
            or InvalidDataException
            or ArgumentException
            or FormatException
            or IOException
            or UnauthorizedAccessException;

    private static bool IsIoError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException;

    private string? TryCreateCorruptBackup()
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath)!;
            var name = Path.GetFileNameWithoutExtension(_filePath);
            var extension = Path.GetExtension(_filePath);
            var timestamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var baseName = $"{name}.corrupt-{timestamp}";

            var backupPath = Path.Combine(directory, baseName + extension);
            var counter = 1;
            while (File.Exists(backupPath))
            {
                backupPath = Path.Combine(directory, $"{baseName}-{counter}{extension}");
                counter++;
            }

            File.Copy(_filePath, backupPath, overwrite: false);
            return backupPath;
        }
        catch (Exception ex) when (IsIoError(ex))
        {
            return null;
        }
    }
}
