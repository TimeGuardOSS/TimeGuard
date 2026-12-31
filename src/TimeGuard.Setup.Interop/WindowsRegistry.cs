using Microsoft.Win32;
using TimeGuard.Setup.Core.Installation;

namespace TimeGuard.Setup.Interop;

/// <summary>Значение реестра для записи (имя, значение, тип).</summary>
public sealed record RegistryValue(string Name, object Value, RegistryValueKind Kind);

/// <summary>Абстракция операций с ключом деинсталляции для тестов без Windows.</summary>
public interface IRegistryOperations
{
    void WriteValues(string subKeyPath, IReadOnlyList<RegistryValue> values);

    string? ReadString(string subKeyPath, string valueName);

    void DeleteKey(string subKeyPath);
}

/// <summary>Запись в HKLM (64-битное представление). Требует проверки на Windows VM.</summary>
public sealed class WindowsRegistryOperations : IRegistryOperations
{
    public void WriteValues(string subKeyPath, IReadOnlyList<RegistryValue> values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subKeyPath);
        ArgumentNullException.ThrowIfNull(values);

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey(subKeyPath, writable: true)
                            ?? throw new InvalidOperationException($"Не удалось создать ключ реестра HKLM\\{subKeyPath}.");
            foreach (var value in values)
            {
                key.SetValue(value.Name, value.Value, value.Kind);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new SetupOperationException(
                $"Не удалось записать параметры удаления в реестр HKLM\\{subKeyPath}: {ex.Message}",
                ex);
        }
    }

    public string? ReadString(string subKeyPath, string valueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subKeyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(valueName);

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subKeyPath, writable: false);
            return key?.GetValue(valueName) as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new SetupOperationException(
                $"Не удалось прочитать параметр «{valueName}» из HKLM\\{subKeyPath}: {ex.Message}",
                ex);
        }
    }

    public void DeleteKey(string subKeyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subKeyPath);

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            baseKey.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new SetupOperationException(
                $"Не удалось удалить ключ реестра HKLM\\{subKeyPath}: {ex.Message}",
                ex);
        }
    }
}

/// <summary>Запись TimeGuard в «Приложения и возможности» Windows.</summary>
public interface IUninstallRegistry
{
    void Register(UninstallRegistrationInfo info);

    string? GetRegisteredVersion();

    void Unregister();
}

/// <summary>
/// Заполняет HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\TimeGuard:
/// отображаемое имя, версия, издатель, путь, значок, команды удаления и флаги NoModify/NoRepair.
/// Требует проверки на Windows VM.
/// </summary>
public sealed class WindowsUninstallRegistry : IUninstallRegistry
{
    private const string DisplayVersionValue = "DisplayVersion";
    private readonly IRegistryOperations _operations;

    public WindowsUninstallRegistry(IRegistryOperations operations)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
    }

    public void Register(UninstallRegistrationInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var quotedUninstaller = $"\"{info.UninstallerPath}\"";
        var values = new List<RegistryValue>
        {
            new("DisplayName", info.DisplayName, RegistryValueKind.String),
            new(DisplayVersionValue, info.DisplayVersion, RegistryValueKind.String),
            new("Publisher", info.Publisher, RegistryValueKind.String),
            new("InstallLocation", info.InstallLocation, RegistryValueKind.String),
            new("DisplayIcon", $"{info.DisplayIconPath},0", RegistryValueKind.String),
            new("UninstallString", quotedUninstaller, RegistryValueKind.String),
            new(
                "QuietUninstallString",
                $"{quotedUninstaller} --quiet --keep-data",
                RegistryValueKind.String),
            new("NoModify", 1, RegistryValueKind.DWord),
            new("NoRepair", 1, RegistryValueKind.DWord),
        };

        _operations.WriteValues(SetupConstants.UninstallRegistrySubKey, values);
    }

    public string? GetRegisteredVersion() =>
        _operations.ReadString(SetupConstants.UninstallRegistrySubKey, DisplayVersionValue);

    public void Unregister() => _operations.DeleteKey(SetupConstants.UninstallRegistrySubKey);
}
