using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using TimeGuard.Service.Ipc;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class WindowsPipeServerStreamFactoryTests
{
    [Fact]
    public void Reuses_single_pipe_security_for_all_server_streams()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var factory = new WindowsPipeServerStreamFactory();
        var security = factory.Security;

        var first = factory.Create("TimeGuard.PipeSecurity.Test." + Guid.NewGuid().ToString("N"));
        Assert.Same(security, factory.Security);
        first.Dispose();

        var second = factory.Create("TimeGuard.PipeSecurity.Test." + Guid.NewGuid().ToString("N"));
        Assert.Same(security, factory.Security);
        second.Dispose();

        var rules = security
            .GetAccessRules(includeExplicit: true, includeInherited: false, targetType: typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>()
            .ToArray();
        Assert.Equal(3, rules.Length);

        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var usersSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);

        var systemRule = Assert.Single(rules, rule => rule.IdentityReference.Equals(systemSid));
        Assert.Equal(AccessControlType.Allow, systemRule.AccessControlType);
        Assert.Equal(PipeAccessRights.FullControl, systemRule.PipeAccessRights);

        var adminsRule = Assert.Single(rules, rule => rule.IdentityReference.Equals(adminsSid));
        Assert.Equal(AccessControlType.Allow, adminsRule.AccessControlType);
        Assert.Equal(PipeAccessRights.FullControl, adminsRule.PipeAccessRights);

        var usersRule = Assert.Single(rules, rule => rule.IdentityReference.Equals(usersSid));
        Assert.Equal(AccessControlType.Allow, usersRule.AccessControlType);
        Assert.NotEqual(PipeAccessRights.FullControl, usersRule.PipeAccessRights);
        Assert.Equal(
            PipeAccessRights.ReadWrite,
            usersRule.PipeAccessRights & PipeAccessRights.ReadWrite);
        Assert.Equal(
            default(PipeAccessRights),
            usersRule.PipeAccessRights
                & (PipeAccessRights.ChangePermissions | PipeAccessRights.TakeOwnership | PipeAccessRights.Delete));
    }
}
