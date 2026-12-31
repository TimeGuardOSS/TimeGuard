namespace TimeGuard.Service.Storage;

/// <summary>
/// Сведения о восстановлении файла хранилища после ошибки чтения, проверки или записи.
/// Исходное содержимое по возможности сохранено в резервной копии, а хранилище
/// продолжает работу со значением по умолчанию.
/// </summary>
public sealed record StorageRecovery(
    string FilePath,
    string? BackupPath,
    Exception Error,
    bool DefaultPersisted,
    Exception? PersistError = null);
