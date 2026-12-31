using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Storage;

public sealed class StorageAccessControlTests
{
    [Fact]
    public void EnsureRestricted_RejectsBlankDirectory()
    {
        var accessControl = new StorageAccessControl();

        Assert.ThrowsAny<ArgumentException>(() => accessControl.EnsureRestricted(" "));
    }

    [Fact]
    public void EnsureRestricted_OnNonWindows_IsNoOp()
    {
        if (OperatingSystem.IsWindows())
        {
            // На Windows реальный ACL проверяется на Windows VM (icacls).
            return;
        }

        using var temp = new TempDirectory();
        var directory = temp.GetPath("missing");
        var accessControl = new StorageAccessControl();

        accessControl.EnsureRestricted(directory);

        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void EnsureRestricted_OnWindows_ProtectsNewTelegramStorageFilesWithSystemAndAdministratorsOnly()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Реальный ACL применяется только на Windows; проверяется на Windows VM.
            return;
        }

        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var bootstrapper = new StorageBootstrapper(
            new SettingsStore(paths),
            new StateStore(paths),
            new PinStore(paths),
            new TelegramSettingsStore(paths),
            new ExtraTimeRequestsStore(paths),
            new TelegramNotificationStateStore(paths),
            new UpdateStateStore(paths),
            new StorageAccessControl(),
            paths,
            NullLogger<StorageBootstrapper>.Instance);

        bootstrapper.Initialize();

        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value;
        var administratorsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value;
        foreach (var filePath in new[]
                 {
                     paths.TelegramSettingsFilePath,
                     paths.ExtraTimeRequestsFilePath,
                     paths.TelegramNotificationStateFilePath,
                     paths.UpdateStateFilePath,
                 })
        {
            var security = new FileInfo(filePath).GetAccessControl();
            Assert.True(security.AreAccessRulesProtected);

            var allowRules = security
                .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Where(rule => rule.AccessControlType == AccessControlType.Allow)
                .ToArray();
            Assert.Equal(2, allowRules.Length);
            Assert.Contains(allowRules, rule => rule.IdentityReference.Value == systemSid);
            Assert.Contains(allowRules, rule => rule.IdentityReference.Value == administratorsSid);
            Assert.All(allowRules, rule => Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights));
        }
    }
}
