namespace TimeGuard.Service.Storage;

/// <summary>
/// Результат загрузки файла: значение, признак создания нового файла и сведения
/// о восстановлении после ошибки, если файл пришлось заменить значением по умолчанию.
/// </summary>
public sealed record StorageLoadResult<T>(T Value, bool WasCreated, StorageRecovery? Recovery = null)
    where T : class
{
    public bool WasRecovered => Recovery is not null;
}
