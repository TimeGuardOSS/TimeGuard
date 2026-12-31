using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Возвращает недавние и наблюдаемые приложения с их статусами по правилам.</summary>
public sealed class ApplicationsCommandHandler : IIpcCommandHandler
{
    private readonly IIpcApplicationsProvider _applicationsProvider;

    public ApplicationsCommandHandler(IIpcApplicationsProvider applicationsProvider)
    {
        _applicationsProvider = applicationsProvider
                                ?? throw new ArgumentNullException(nameof(applicationsProvider));
    }

    public Type RequestType => typeof(ApplicationsRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        return IpcResponse.OkApplications(_applicationsProvider.Build());
    }
}
