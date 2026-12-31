using TimeGuard.Agent;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Запускает фоновый цикл агента и передаёт каждый шаг в
/// <see cref="ViewModels.AgentStatusViewModel"/> через UI-диспетчер, чтобы
/// изменения свойств и уведомления приходили в поток интерфейса.
/// </summary>
public sealed class AgentLoopHost
{
    private readonly AgentLoop _loop;
    private readonly ViewModels.AgentStatusViewModel _status;
    private readonly IUiDispatcher _dispatcher;

    public AgentLoopHost(
        AgentLoop loop,
        ViewModels.AgentStatusViewModel status,
        IUiDispatcher dispatcher)
    {
        _loop = loop ?? throw new ArgumentNullException(nameof(loop));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public Task RunAsync(CancellationToken cancellationToken = default) =>
        _loop.RunAsync(
            result =>
            {
                _dispatcher.Post(() => _status.ApplyTick(result));
                return Task.CompletedTask;
            },
            cancellationToken);
}
