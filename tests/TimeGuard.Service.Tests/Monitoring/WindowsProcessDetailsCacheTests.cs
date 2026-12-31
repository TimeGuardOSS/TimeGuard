using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class WindowsProcessDetailsCacheTests
{
    private static readonly DateTimeOffset Started = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);

    private sealed class FakeDetailsSource : IWindowsProcessDetailsSource
    {
        public Func<int, DateTimeOffset?> StartTimeHandler { get; set; } = _ => Started;

        public Func<int, WindowsProcessDetails> ResolveHandler { get; set; } = pid =>
            new WindowsProcessDetails($@"C:\Apps\app{pid}.exe", Started, @"TESTPC\Child");

        public int StartTimeCalls { get; private set; }

        public int ResolveCalls { get; private set; }

        public DateTimeOffset? TryGetStartTime(int processId)
        {
            StartTimeCalls++;
            return StartTimeHandler(processId);
        }

        public WindowsProcessDetails ResolveProcessDetails(int processId)
        {
            ResolveCalls++;
            return ResolveHandler(processId);
        }
    }

    [Fact]
    public void GetOrResolve_caches_details_and_validates_start_time()
    {
        var source = new FakeDetailsSource();
        var cache = new WindowsProcessDetailsCache(source);

        var first = cache.GetOrResolve(42);
        var second = cache.GetOrResolve(42);

        Assert.Equal(first, second);
        Assert.Equal(@"C:\Apps\app42.exe", second.ExecutablePath);
        Assert.Equal(Started, second.StartTime);
        Assert.Equal(@"TESTPC\Child", second.Owner);
        Assert.Equal(1, source.ResolveCalls);
        Assert.Equal(1, source.StartTimeCalls);
    }

    [Fact]
    public void GetOrResolve_refreshes_details_when_pid_was_reused()
    {
        var source = new FakeDetailsSource();
        var cache = new WindowsProcessDetailsCache(source);
        Assert.Equal(@"C:\Apps\app42.exe", cache.GetOrResolve(42).ExecutablePath);

        var reusedAt = Started.AddMinutes(5);
        source.StartTimeHandler = _ => reusedAt;
        source.ResolveHandler = _ =>
            new WindowsProcessDetails(@"C:\Other\new.exe", reusedAt, @"TESTPC\Other");

        var refreshed = cache.GetOrResolve(42);

        Assert.Equal(@"C:\Other\new.exe", refreshed.ExecutablePath);
        Assert.Equal(reusedAt, refreshed.StartTime);
        Assert.Equal(@"TESTPC\Other", refreshed.Owner);
        Assert.Equal(2, source.ResolveCalls);
    }

    [Fact]
    public void GetOrResolve_does_not_cache_details_without_start_time()
    {
        var source = new FakeDetailsSource
        {
            ResolveHandler = _ => new WindowsProcessDetails(@"C:\Apps\app42.exe", null, null),
        };
        var cache = new WindowsProcessDetailsCache(source);

        cache.GetOrResolve(42);
        cache.GetOrResolve(42);

        Assert.Equal(2, source.ResolveCalls);
        Assert.Equal(0, source.StartTimeCalls);
    }

    [Fact]
    public void Prune_removes_entries_for_missing_processes()
    {
        var source = new FakeDetailsSource();
        var cache = new WindowsProcessDetailsCache(source);

        cache.GetOrResolve(10);
        cache.GetOrResolve(20);
        cache.Prune(new HashSet<int> { 10 });

        cache.GetOrResolve(10);
        cache.GetOrResolve(20);

        Assert.Equal(3, source.ResolveCalls);
    }

    [Fact]
    public void Constructor_validates_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => new WindowsProcessDetailsCache(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WindowsProcessDetailsCache(new FakeDetailsSource(), maxEntries: 0));
    }
}
