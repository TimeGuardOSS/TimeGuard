using TimeGuard.Service.Scheduling;

namespace TimeGuard.Service.Tests.Scheduling;

public sealed class SchedulingOptionsTests
{
    [Fact]
    public void Defaults_are_five_second_tick_six_second_cap_and_ten_second_state_save()
    {
        var options = new SchedulingOptions();

        Assert.Equal(TimeSpan.FromSeconds(5), options.TickInterval);
        Assert.Equal(TimeSpan.FromSeconds(6), options.MaxConsumeInterval);
        Assert.Equal(TimeSpan.FromSeconds(10), options.StateSaveInterval);
        options.Validate();
    }

    [Fact]
    public void Custom_positive_intervals_are_accepted()
    {
        var options = new SchedulingOptions
        {
            TickInterval = TimeSpan.FromMilliseconds(250),
            MaxConsumeInterval = TimeSpan.FromMilliseconds(500),
            StateSaveInterval = TimeSpan.FromSeconds(3),
        };

        options.Validate();

        Assert.Equal(TimeSpan.FromMilliseconds(250), options.TickInterval);
        Assert.Equal(TimeSpan.FromMilliseconds(500), options.MaxConsumeInterval);
        Assert.Equal(TimeSpan.FromSeconds(3), options.StateSaveInterval);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Invalid_tick_interval_is_rejected(int milliseconds)
    {
        var options = new SchedulingOptions { TickInterval = TimeSpan.FromMilliseconds(milliseconds) };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Invalid_max_consume_interval_is_rejected(int milliseconds)
    {
        var options = new SchedulingOptions { MaxConsumeInterval = TimeSpan.FromMilliseconds(milliseconds) };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Invalid_state_save_interval_is_rejected(int milliseconds)
    {
        var options = new SchedulingOptions { StateSaveInterval = TimeSpan.FromMilliseconds(milliseconds) };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
}
