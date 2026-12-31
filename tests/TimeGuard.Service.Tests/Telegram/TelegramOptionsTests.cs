using TimeGuard.Core;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramOptionsTests
{
    [Fact]
    public void Defaults_match_core_rules_and_documented_client_timings()
    {
        var options = new TelegramOptions();

        Assert.Equal(ExtraTimeRequestRules.ApprovalTtl, options.ApprovalTtl);
        Assert.Equal(ExtraTimeRequestRules.MaxRequestsPerHour, options.MaxRequestsPerHour);
        Assert.Equal(TimeSpan.FromSeconds(25), options.LongPollTimeout);
        Assert.Equal(TimeSpan.FromSeconds(1), options.ErrorBackoff);
        Assert.Equal(TimeSpan.FromSeconds(60), options.MaxErrorBackoff);
        Assert.Equal(TimeSpan.FromSeconds(15), options.RequestTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), options.CleanupInterval);
        Assert.Equal(TimeSpan.FromSeconds(5), options.NotificationPollInterval);
        Assert.Equal(10, options.ApprovalTtl.TotalMinutes);
        Assert.Equal(3, options.MaxRequestsPerHour);
        options.Validate();
    }

    [Fact]
    public void Custom_valid_options_pass_validation()
    {
        var options = new TelegramOptions
        {
            ApprovalTtl = TimeSpan.FromMinutes(3),
            MaxRequestsPerHour = 7,
            LongPollTimeout = TimeSpan.FromSeconds(1),
            ErrorBackoff = TimeSpan.FromMilliseconds(10),
            MaxErrorBackoff = TimeSpan.FromMilliseconds(50),
            RequestTimeout = TimeSpan.FromSeconds(2),
            CleanupInterval = TimeSpan.FromSeconds(3),
            NotificationPollInterval = TimeSpan.FromSeconds(1),
        };

        options.Validate();
    }

    [Fact]
    public void Invalid_options_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { ApprovalTtl = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { ApprovalTtl = TimeSpan.FromSeconds(-1) }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { MaxRequestsPerHour = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { MaxRequestsPerHour = TelegramOptions.MaxMaxRequestsPerHour + 1 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { LongPollTimeout = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { LongPollTimeout = TelegramOptions.MaxLongPollTimeout + TimeSpan.FromSeconds(1) }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { ErrorBackoff = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { MaxErrorBackoff = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions
            {
                ErrorBackoff = TimeSpan.FromSeconds(61),
                MaxErrorBackoff = TimeSpan.FromSeconds(60),
            }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { RequestTimeout = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { CleanupInterval = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TelegramOptions { NotificationPollInterval = TimeSpan.Zero }.Validate());
    }
}
