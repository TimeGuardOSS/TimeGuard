using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Адаптер для тестовых и внешних реализаций <see cref="IProcessSnapshotProvider"/>,
/// которые не поддерживают облегчённый запрос путей.
/// </summary>
internal sealed class ProcessPathProviderAdapter : IProcessPathProvider
{
    private readonly IProcessSnapshotProvider _provider;

    public ProcessPathProviderAdapter(IProcessSnapshotProvider provider)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
    }

    public IReadOnlyList<RunningProcess> GetProcessPaths(IReadOnlySet<int> monitoredSessionIds) =>
        _provider.GetProcesses(monitoredSessionIds);
}
