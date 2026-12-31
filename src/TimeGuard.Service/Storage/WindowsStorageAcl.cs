using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace TimeGuard.Service.Storage;

/// <summary>
/// Явный ACL каталога данных TimeGuard: только SYSTEM и Administrators.
/// Наследование у существующих объектов отключается, затем те же права задаются
/// рекурсивно на все вложенные каталоги и файлы (включая логи).
/// Требует проверки на Windows VM (icacls).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsStorageAcl
{
    public static void Apply(string directory)
    {
        var root = Path.GetFullPath(directory);
        Directory.CreateDirectory(root);

        ApplyToDirectory(root);

        foreach (var subDirectory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            ApplyToDirectory(subDirectory);
        }

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            ApplyToFile(file);
        }
    }

    private static void ApplyToDirectory(string path)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        AddFullControlRules(security, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
        new DirectoryInfo(path).SetAccessControl(security);
    }

    private static void ApplyToFile(string path)
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        AddFullControlRules(security, InheritanceFlags.None);
        new FileInfo(path).SetAccessControl(security);
    }

    private static void AddFullControlRules(FileSystemSecurity security, InheritanceFlags inheritanceFlags)
    {
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        security.AddAccessRule(new FileSystemAccessRule(
            system,
            FileSystemRights.FullControl,
            inheritanceFlags,
            PropagationFlags.None,
            AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            administrators,
            FileSystemRights.FullControl,
            inheritanceFlags,
            PropagationFlags.None,
            AccessControlType.Allow));
    }
}
