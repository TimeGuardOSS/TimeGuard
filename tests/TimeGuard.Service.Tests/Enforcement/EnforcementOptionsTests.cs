using TimeGuard.Service.Enforcement;

namespace TimeGuard.Service.Tests.Enforcement;

public sealed class EnforcementOptionsTests
{
    [Fact]
    public void Default_close_timeout_is_three_seconds()
    {
        var options = new EnforcementOptions();

        Assert.Equal(TimeSpan.FromSeconds(3), options.CloseTimeout);
        options.Validate();
    }

    [Fact]
    public void Custom_positive_close_timeout_is_accepted()
    {
        var options = new EnforcementOptions { CloseTimeout = TimeSpan.FromSeconds(5) };

        options.Validate();
        Assert.Equal(TimeSpan.FromSeconds(5), options.CloseTimeout);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(601)]
    public void Invalid_close_timeout_is_rejected(int seconds)
    {
        var options = new EnforcementOptions { CloseTimeout = TimeSpan.FromSeconds(seconds) };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
}
