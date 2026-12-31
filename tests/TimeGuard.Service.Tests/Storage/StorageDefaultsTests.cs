using TimeGuard.Core;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Storage;

public sealed class StorageDefaultsTests
{
    [Fact]
    public void CreateSettings_UsesDefaultLimitsResetHourAndSystemUnlimitedRules()
    {
        var settings = StorageDefaults.CreateSettings();

        Assert.Equal(TimeGuardSettings.DefaultResetHour, settings.ResetHour);
        Assert.NotEmpty(settings.SystemRoot);
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            Assert.Equal(TimeGuardSettings.DefaultDailyLimitMinutes, settings.GetLimitMinutes(day));
        }

        Assert.Equal(DefaultAppRules.Create(settings.SystemRoot).Count, settings.AppRules.Count);
        Assert.All(settings.AppRules, rule => Assert.Equal(AppStatus.Unlimited, rule.Status));
        settings.Validate();
    }

    [Fact]
    public void CreateState_IsEmptyUninitializedState()
    {
        var state = StorageDefaults.CreateState();

        Assert.Equal(TimeGuardState.CurrentVersion, state.Version);
        Assert.Equal(string.Empty, state.LogicalDay);
        Assert.Equal(0, state.SpentMs);
        Assert.Empty(state.SpentByAppMs);
        Assert.False(state.ClockRollbackDetected);
        state.Validate();
    }
}
