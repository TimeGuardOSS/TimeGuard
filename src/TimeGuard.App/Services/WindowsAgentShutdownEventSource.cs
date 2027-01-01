using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Threading;
using TimeGuard.App.Core.Services;
using TimeGuard.Ipc.Protocol;

namespace TimeGuard.App.Services;

/// <summary>
/// Opens the installer shutdown event for waiting only. The event is created by
/// the elevated installer with a separate access rule for signaling.
/// </summary>
public sealed class WindowsAgentShutdownEventSource : IAgentShutdownEventSource
{
    private readonly string _eventName;

    public WindowsAgentShutdownEventSource()
        : this(AppContext.BaseDirectory)
    {
    }

    internal WindowsAgentShutdownEventSource(string installDirectory)
    {
        _eventName = AgentLifecycleProtocol.GetShutdownRequestEventName(installDirectory);
    }

    public WaitHandle? TryOpen()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return EventWaitHandleAcl.TryOpenExisting(
                _eventName,
                EventWaitHandleRights.Synchronize,
                out var signal)
                ? signal
                : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException
                                       or IOException
                                       or WaitHandleCannotBeOpenedException)
        {
            Debug.WriteLine(
                $"TimeGuard: could not open the agent shutdown event: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }
}
