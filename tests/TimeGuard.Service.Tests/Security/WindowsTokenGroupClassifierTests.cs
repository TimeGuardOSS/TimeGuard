using TimeGuard.Windows;

namespace TimeGuard.Service.Tests.Security;

public sealed class WindowsTokenGroupClassifierTests
{
    private static WindowsTokenGroup Group(string sid, uint attributes = 0x7) =>
        new(sid, attributes);

    [Fact]
    public void Full_administrator_group_is_administrator()
    {
        var groups = new[]
        {
            Group("S-1-5-21-1000-2000-3000-513"),
            Group(WindowsTokenGroupClassifier.BuiltinAdministratorsSid),
            Group("S-1-5-11"),
        };

        Assert.True(WindowsTokenGroupClassifier.IsAdministrator(groups));
    }

    [Fact]
    public void Deny_only_administrator_group_from_filtered_token_is_administrator()
    {
        // В фильтрованном токене UAC Administrators остаётся с атрибутом
        // SE_GROUP_USE_FOR_DENY_ONLY (0x10), а WindowsIdentity.Groups его скрывает.
        var groups = new[]
        {
            Group("S-1-5-21-1000-2000-3000-513"),
            Group(WindowsTokenGroupClassifier.BuiltinAdministratorsSid, 0x10),
            Group("S-1-5-114", 0x10),
        };

        Assert.True(WindowsTokenGroupClassifier.IsAdministrator(groups));
    }

    [Fact]
    public void Local_system_is_administrator()
    {
        var groups = new[] { Group(WindowsTokenGroupClassifier.LocalSystemSid) };

        Assert.True(WindowsTokenGroupClassifier.IsAdministrator(groups));
    }

    [Fact]
    public void Limited_elevation_type_is_administrator_even_without_admin_group()
    {
        var groups = new[] { Group("S-1-5-21-1000-2000-3000-513") };

        Assert.True(WindowsTokenGroupClassifier.IsAdministrator(groups, isLimitedElevation: true));
    }

    [Fact]
    public void Child_groups_are_not_administrator()
    {
        var groups = new[]
        {
            Group("S-1-5-21-1000-2000-3000-1001"),
            Group("S-1-5-32-545"),
            Group("S-1-1-0"),
            Group("S-1-5-11"),
        };

        Assert.False(WindowsTokenGroupClassifier.IsAdministrator(groups));
    }

    [Fact]
    public void Empty_or_missing_groups_are_not_administrator()
    {
        Assert.False(WindowsTokenGroupClassifier.IsAdministrator([]));
        Assert.False(WindowsTokenGroupClassifier.IsAdministrator(null));
    }
}
