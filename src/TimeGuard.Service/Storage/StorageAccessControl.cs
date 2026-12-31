namespace TimeGuard.Service.Storage;

/// <summary>
/// Фасад ограничения прав: на Windows применяет ACL только для SYSTEM и Administrators,
/// на Linux (тесты и разработка) работает как no-op. Windows-часть изолирована
/// в <see cref="WindowsStorageAcl"/>.
/// </summary>
public sealed class StorageAccessControl : IStorageAccessControl
{
    public void EnsureRestricted(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        WindowsStorageAcl.Apply(directory);
    }
}
