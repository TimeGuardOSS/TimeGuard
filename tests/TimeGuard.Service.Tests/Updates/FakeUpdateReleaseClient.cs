using TimeGuard.Core;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Updates;

internal sealed class FakeUpdateReleaseClient : IUpdateReleaseClient
{
    private readonly object _sync = new();
    private readonly List<SemanticVersion> _requests = [];

    public Func<SemanticVersion, CancellationToken, Task<UpdateReleaseLookup>>? Handler { get; set; }

    public UpdateReleaseLookup Result { get; set; } = new();

    public int Calls
    {
        get
        {
            lock (_sync)
            {
                return _requests.Count;
            }
        }
    }

    public IReadOnlyList<SemanticVersion> Requests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToArray();
            }
        }
    }

    public Task<UpdateReleaseLookup> GetLatestAsync(
        SemanticVersion currentVersion,
        CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _requests.Add(currentVersion);
        }

        return Handler is not null
            ? Handler(currentVersion, cancellationToken)
            : Task.FromResult(Result);
    }

    public async Task WaitForCallsAsync(int expectedCount, int timeoutMilliseconds = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (Calls < expectedCount)
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException(
                    $"Timed out waiting for {expectedCount} update client calls; observed {Calls}.");
            }

            await Task.Delay(10);
        }
    }
}
