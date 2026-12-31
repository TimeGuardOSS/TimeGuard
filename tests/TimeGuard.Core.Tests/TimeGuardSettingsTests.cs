namespace TimeGuard.Core.Tests;

public class TimeGuardSettingsTests
{
    [Fact]
    public void Defaults_are_180_minutes_for_every_weekday_and_reset_at_4()
    {
        var settings = TimeGuardSettings.CreateDefault();

        Assert.Equal(4, settings.ResetHour);
        Assert.Equal([10, 5, 1], settings.WarningThresholdMinutes);
        Assert.Equal(7, settings.DailyLimitMinutes.Count);
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            Assert.Equal(180, settings.GetLimitMinutes(day));
            Assert.Equal(TimeSpan.FromHours(3), settings.GetLimit(day));
        }
    }

    [Fact]
    public void Default_rules_include_system_components_as_unlimited()
    {
        var settings = TimeGuardSettings.CreateDefault();
        var matcher = new AppRuleMatcher(settings.AppRules, settings.SystemRoot);

        Assert.NotEmpty(settings.AppRules);
        Assert.All(settings.AppRules, rule => Assert.Equal(AppStatus.Unlimited, rule.Status));
        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"C:\Windows\explorer.exe"));
        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"C:\Windows\ImmersiveControlPanel\SystemSettings.exe"));
    }

    [Fact]
    public void Default_rules_follow_custom_system_root()
    {
        var settings = TimeGuardSettings.CreateDefault(@"D:\Win");
        var matcher = new AppRuleMatcher(settings.AppRules, settings.SystemRoot);

        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"D:\Win\explorer.exe"));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"C:\Windows\explorer.exe"));
    }

    [Fact]
    public void Limits_are_per_weekday_and_logical_day_uses_its_weekday()
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.SetLimit(DayOfWeek.Monday, 60);
        settings.SetLimit(DayOfWeek.Sunday, 240);

        Assert.Equal(60, settings.GetLimitMinutes(DayOfWeek.Monday));
        Assert.Equal(240, settings.GetLimitMinutes(DayOfWeek.Sunday));
        Assert.Equal(180, settings.GetLimitMinutes(DayOfWeek.Tuesday));

        // Вторник 03:00 относится к понедельнику.
        var logicalDay = LogicalDay.GetLogicalDay(new DateTime(2026, 12, 22, 3, 0, 0), settings.ResetHour);
        Assert.Equal(DayOfWeek.Monday, logicalDay.DayOfWeek);
        Assert.Equal(TimeSpan.FromMinutes(60), settings.GetLimit(logicalDay));
    }

    [Fact]
    public void Missing_weekday_falls_back_to_default()
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.DailyLimitMinutes.Remove(DayOfWeek.Wednesday);

        Assert.Equal(180, settings.GetLimitMinutes(DayOfWeek.Wednesday));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1441)]
    public void Limit_out_of_range_throws(int minutes)
    {
        var settings = TimeGuardSettings.CreateDefault();
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.SetLimit(DayOfWeek.Monday, minutes));

        settings.DailyLimitMinutes[DayOfWeek.Monday] = minutes;
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.Validate());
    }

    [Fact]
    public void Limit_zero_is_allowed()
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.SetLimit(DayOfWeek.Monday, 0);
        settings.Validate();

        Assert.Equal(TimeSpan.Zero, settings.GetLimit(DayOfWeek.Monday));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(24)]
    public void Invalid_reset_hour_fails_validation(int resetHour)
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.ResetHour = resetHour;

        Assert.Throws<ArgumentOutOfRangeException>(() => settings.Validate());
    }

    [Fact]
    public void Empty_system_root_fails_validation()
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.SystemRoot = " ";

        Assert.Throws<ArgumentException>(() => settings.Validate());
    }

    [Fact]
    public void Invalid_rule_fails_validation()
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.AppRules.Add(new AppRule { Sha256 = "not-a-hash", Status = AppStatus.Forbidden });

        Assert.Throws<ArgumentException>(() => settings.Validate());
    }

    [Theory]
    [InlineData(AppStatus.Forbidden)]
    [InlineData(AppStatus.Normal)]
    public void Child_inheritance_is_allowed_only_for_unlimited_rules(AppStatus status)
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.AppRules.Add(new AppRule
        {
            Path = @"C:\APPS\TOOL.EXE",
            Status = status,
            ChildInheritance = ChildInheritanceMode.AllDescendants,
        });

        Assert.Throws<ArgumentException>(() => settings.Validate());
    }

    [Theory]
    [InlineData(new[] { 0, 5, 1 })]
    [InlineData(new[] { 1441, 5, 1 })]
    [InlineData(new[] { 1, 5, 10 })]
    [InlineData(new[] { 10, 10, 1 })]
    [InlineData(new[] { 10, 5, 5 })]
    public void Invalid_warning_thresholds_fail_validation(int[] thresholds)
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.WarningThresholdMinutes = [.. thresholds];

        Assert.ThrowsAny<ArgumentException>(() => settings.Validate());
    }

    [Fact]
    public void Warning_thresholds_allow_empty_and_single_values()
    {
        var settings = TimeGuardSettings.CreateDefault();

        settings.WarningThresholdMinutes = [];
        settings.Validate();
        Assert.Empty(settings.WarningThresholdMinutes);

        settings.WarningThresholdMinutes = [45];
        settings.Validate();
        Assert.Equal([45], settings.WarningThresholdMinutes);
    }

    [Fact]
    public void Clone_creates_independent_deep_copy()
    {
        var original = TimeGuardSettings.CreateDefault(@"D:\Win");
        original.ResetHour = 5;
        original.SetLimit(DayOfWeek.Monday, 45);
        original.WarningThresholdMinutes = [15, 5, 1];
        original.AppRules[0].ChildInheritance = ChildInheritanceMode.AllDescendants;
        var rulesCount = original.AppRules.Count;

        var clone = original.Clone();
        clone.ResetHour = 6;
        clone.SetLimit(DayOfWeek.Monday, 90);
        clone.WarningThresholdMinutes[0] = 20;
        clone.AppRules[0].Status = AppStatus.Forbidden;
        clone.AppRules[0].ChildInheritance = ChildInheritanceMode.None;
        clone.AppRules.Add(AppRule.CreatePath(@"C:\Games\bad.exe", AppStatus.Forbidden, original.SystemRoot));

        Assert.Equal(5, original.ResetHour);
        Assert.Equal(45, original.GetLimitMinutes(DayOfWeek.Monday));
        Assert.Equal([15, 5, 1], original.WarningThresholdMinutes);
        Assert.Equal(rulesCount, original.AppRules.Count);
        Assert.Equal(AppStatus.Unlimited, original.AppRules[0].Status);
        Assert.Equal(ChildInheritanceMode.AllDescendants, original.AppRules[0].ChildInheritance);
        Assert.Equal(6, clone.ResetHour);
        Assert.Equal(90, clone.GetLimitMinutes(DayOfWeek.Monday));
        Assert.Equal([20, 5, 1], clone.WarningThresholdMinutes);
        Assert.NotSame(original.DailyLimitMinutes, clone.DailyLimitMinutes);
        Assert.NotSame(original.WarningThresholdMinutes, clone.WarningThresholdMinutes);
        Assert.NotSame(original.AppRules, clone.AppRules);
        Assert.NotSame(original.AppRules[0], clone.AppRules[0]);
    }

    [Fact]
    public void Auto_check_for_updates_defaults_to_true_and_clone_copies_false()
    {
        var defaults = TimeGuardSettings.CreateDefault();
        Assert.True(defaults.AutoCheckForUpdates);

        defaults.AutoCheckForUpdates = false;
        var clone = defaults.Clone();
        Assert.False(clone.AutoCheckForUpdates);

        clone.AutoCheckForUpdates = true;
        Assert.False(defaults.AutoCheckForUpdates);
    }

}
