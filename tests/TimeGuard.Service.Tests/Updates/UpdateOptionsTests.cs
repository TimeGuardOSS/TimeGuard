using TimeGuard.Service.Hosting;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Updates;

public sealed class UpdateOptionsTests
{
    [Fact]
    public void Defaults_match_documented_values()
    {
        var options = new UpdateOptions();

        Assert.Equal(TimeSpan.FromSeconds(15), options.RequestTimeout);
        Assert.Equal(TimeSpan.FromHours(1), options.RetryDelay);
        Assert.Equal(4 * 1024 * 1024, options.MaxResponseBytes);
        options.Validate();
    }

    [Fact]
    public void Custom_valid_options_pass_validation()
    {
        var options = new UpdateOptions
        {
            RequestTimeout = TimeSpan.FromSeconds(2),
            RetryDelay = TimeSpan.FromMinutes(5),
            MaxResponseBytes = 1024,
        };

        options.Validate();
    }

    [Fact]
    public void Invalid_options_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new UpdateOptions { RequestTimeout = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new UpdateOptions { RequestTimeout = TimeSpan.FromSeconds(-1) }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new UpdateOptions { RetryDelay = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new UpdateOptions { RetryDelay = TimeSpan.FromMinutes(-1) }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new UpdateOptions { MaxResponseBytes = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new UpdateOptions { MaxResponseBytes = -1 }.Validate());
    }

    [Fact]
    public void Resolver_uses_defaults_or_provided_update_options()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        var defaultResolved = ServiceHostOptionResolver.Resolve(
            paths,
            new ServiceHostOptions());
        Assert.Equal(TimeSpan.FromSeconds(15), defaultResolved.UpdateOptions.RequestTimeout);
        Assert.Equal(TimeSpan.FromHours(1), defaultResolved.UpdateOptions.RetryDelay);
        Assert.Equal(UpdateOptions.DefaultMaxResponseBytes, defaultResolved.UpdateOptions.MaxResponseBytes);

        var custom = new UpdateOptions
        {
            RequestTimeout = TimeSpan.FromSeconds(3),
            RetryDelay = TimeSpan.FromMinutes(10),
            MaxResponseBytes = 4096,
        };
        var customResolved = ServiceHostOptionResolver.Resolve(
            paths,
            new ServiceHostOptions { UpdateOptions = custom });
        Assert.Same(custom, customResolved.UpdateOptions);
    }

    [Fact]
    public void Resolver_rejects_invalid_update_options()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostOptionResolver.Resolve(
                paths,
                new ServiceHostOptions
                {
                    UpdateOptions = new UpdateOptions { MaxResponseBytes = 0 },
                }));
    }
}
