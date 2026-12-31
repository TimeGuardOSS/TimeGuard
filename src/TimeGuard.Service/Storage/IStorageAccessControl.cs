namespace TimeGuard.Service.Storage;

/// <summary>Ограничение прав доступа к каталогу данных службы.</summary>
public interface IStorageAccessControl
{
    /// <summary>
    /// На Windows создаёт каталог при необходимости и ограничивает доступ к нему
    /// и вложенным файлам; на других платформах ничего не делает.
    /// </summary>
    void EnsureRestricted(string directory);
}
