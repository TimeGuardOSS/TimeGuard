namespace TimeGuard.Core.Tests;

public class AppRuleMatcherTests
{
    private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string HashB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void Unknown_app_is_normal()
    {
        var matcher = new AppRuleMatcher(TimeGuardSettings.CreateDefault().AppRules);

        Assert.Equal(AppStatus.Normal, matcher.Classify(@"C:\Games\Unknown\game.exe"));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"C:\Games\Unknown\game.exe", HashA));
        Assert.Equal(AppStatus.Normal, matcher.Classify(null));
        Assert.Equal(AppStatus.Normal, matcher.Classify(""));
    }

    [Theory]
    [InlineData(@"C:\Windows\explorer.exe")]
    [InlineData("c:/windows/EXPLORER.EXE")]
    [InlineData(@"%SystemRoot%\explorer.exe")]
    [InlineData(@"C:\Windows\ImmersiveControlPanel\SystemSettings.exe")]
    public void Default_system_components_are_unlimited(string path)
    {
        var matcher = new AppRuleMatcher(TimeGuardSettings.CreateDefault().AppRules);

        Assert.Equal(AppStatus.Unlimited, matcher.Classify(path));
    }

    [Fact]
    public void Default_rules_do_not_make_other_apps_unlimited()
    {
        var matcher = new AppRuleMatcher(TimeGuardSettings.CreateDefault().AppRules);

        Assert.Equal(AppStatus.Normal, matcher.Classify(@"C:\Windows\System32\notepad.exe"));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"C:\Games\explorer.exe"));
    }

    [Fact]
    public void Path_matching_is_exact_and_case_insensitive()
    {
        var matcher = new AppRuleMatcher([AppRule.CreatePath(@"C:\Tools\game.exe", AppStatus.Forbidden)]);

        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"C:\Tools\game.exe"));
        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"c:/TOOLS/GAME.EXE"));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"C:\Tools\other.exe"));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"C:\Tools2\game.exe"));
    }

    [Fact]
    public void Rule_paths_are_normalized()
    {
        var matcher = new AppRuleMatcher(
            [new AppRule { Path = "c:/tools/../tools/game.exe", Status = AppStatus.Forbidden }]);

        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"C:\Tools\game.exe"));
    }

    [Fact]
    public void Hash_matches_copied_file_with_different_path()
    {
        var matcher = new AppRuleMatcher([AppRule.CreateHash(HashA, AppStatus.Forbidden)]);

        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"C:\Games\game.exe", HashA));
        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"D:\Copy\renamed.exe", HashA.ToUpperInvariant()));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"D:\Copy\renamed.exe", HashB));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"D:\Copy\renamed.exe"));
    }

    [Fact]
    public void Forbidden_beats_unlimited_for_same_path()
    {
        var matcher = new AppRuleMatcher(
        [
            AppRule.CreatePath(@"C:\Windows\explorer.exe", AppStatus.Unlimited),
            AppRule.CreatePath(@"C:\Windows\explorer.exe", AppStatus.Forbidden),
        ]);

        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"C:\Windows\explorer.exe"));
    }

    [Fact]
    public void Forbidden_beats_unlimited_regardless_of_rule_order()
    {
        var matcher = new AppRuleMatcher(
        [
            AppRule.CreatePath(@"C:\Windows\explorer.exe", AppStatus.Forbidden),
            AppRule.CreatePath(@"C:\Windows\explorer.exe", AppStatus.Unlimited),
        ]);

        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"C:\Windows\explorer.exe"));
    }

    [Fact]
    public void Forbidden_hash_beats_unlimited_path()
    {
        var matcher = new AppRuleMatcher(
        [
            AppRule.CreatePath(@"C:\Apps\tool.exe", AppStatus.Unlimited),
            AppRule.CreateHash(HashA, AppStatus.Forbidden),
        ]);

        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"C:\Apps\tool.exe", HashA));
        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"C:\Apps\tool.exe", HashB));
        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"C:\Apps\tool.exe"));
    }

    [Fact]
    public void Forbidden_path_beats_unlimited_hash()
    {
        var matcher = new AppRuleMatcher(
        [
            AppRule.CreateHash(HashA, AppStatus.Unlimited),
            AppRule.CreatePath(@"C:\Apps\tool.exe", AppStatus.Forbidden),
        ]);

        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"C:\Apps\tool.exe", HashA));
        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"C:\Other\tool.exe", HashA));
    }

    [Fact]
    public void Rule_with_path_and_hash_matches_either()
    {
        var rule = new AppRule { Path = @"C:\Apps\tool.exe", Sha256 = HashA, Status = AppStatus.Unlimited };
        var matcher = new AppRuleMatcher([rule]);

        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"C:\Apps\tool.exe"));
        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"D:\Copied\tool.exe", HashA));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"D:\Copied\tool.exe", HashB));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"D:\Copied\other.exe"));
    }

    [Fact]
    public void Normal_rule_does_not_override_unlimited_rule()
    {
        var matcher = new AppRuleMatcher(
        [
            AppRule.CreatePath(@"C:\Apps\tool.exe", AppStatus.Normal),
            AppRule.CreatePath(@"C:\Apps\tool.exe", AppStatus.Unlimited),
        ]);

        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"C:\Apps\tool.exe"));
    }

    [Fact]
    public void Protected_path_is_unlimited_and_overrides_forbidden_rule()
    {
        const string agent = @"C:\Program Files\TimeGuard\TimeGuard.App.exe";
        var matcher = new AppRuleMatcher(
            [AppRule.CreatePath(agent, AppStatus.Forbidden)],
            protectedPaths: [agent]);

        Assert.Equal(AppStatus.Unlimited, matcher.Classify(agent));
        Assert.Equal(
            AppStatus.Unlimited,
            matcher.Classify(@"c:/program files/timeguard/./TimeGuard.App.exe", HashA));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"C:\Other\TimeGuard.App.exe"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative.exe")]
    public void Invalid_protected_path_is_rejected(string path)
    {
        Assert.Throws<ArgumentException>(() =>
            new AppRuleMatcher([], protectedPaths: [path]));
    }

    [Fact]
    public void Invalid_rules_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new AppRuleMatcher([new AppRule { Status = AppStatus.Forbidden }]));
        Assert.Throws<ArgumentException>(() => new AppRuleMatcher([new AppRule { Sha256 = "xyz", Status = AppStatus.Forbidden }]));
        Assert.Throws<ArgumentException>(() => new AppRuleMatcher([new AppRule { Path = @"C:\a.exe", Status = (AppStatus)99 }]));
        Assert.Throws<ArgumentException>(() => new AppRuleMatcher(
        [
            new AppRule
            {
                Path = @"C:\a.exe",
                Status = AppStatus.Forbidden,
                ChildInheritance = ChildInheritanceMode.AllDescendants,
            },
        ]));
        Assert.Throws<ArgumentException>(() => new AppRuleMatcher(
        [
            new AppRule
            {
                Path = @"C:\a.exe",
                Status = AppStatus.Unlimited,
                ChildInheritance = (ChildInheritanceMode)99,
            },
        ]));
        Assert.Throws<ArgumentException>(() => new AppRuleMatcher([null!]));
    }

    [Fact]
    public void Rule_factories_normalize_values()
    {
        var pathRule = AppRule.CreatePath("c:/apps/../apps/tool.exe", AppStatus.Unlimited);
        var hashRule = AppRule.CreateHash(" " + HashA.ToUpperInvariant() + " ", AppStatus.Forbidden);

        Assert.Equal(@"C:\APPS\TOOL.EXE", pathRule.Path);
        Assert.Equal(HashA, hashRule.Sha256);
    }
}
