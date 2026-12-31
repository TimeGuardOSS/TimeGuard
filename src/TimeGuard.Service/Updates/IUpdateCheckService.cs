using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Updates;

/// <summary>Service-side update check state exposed to administrator IPC handlers.</summary>
public interface IUpdateCheckService
{
    IpcUpdateStatusSnapshot GetSnapshot();

    void RequestManualCheck();

    IpcUpdateStatusSnapshot SetAutoCheckEnabled(bool enabled);
}
