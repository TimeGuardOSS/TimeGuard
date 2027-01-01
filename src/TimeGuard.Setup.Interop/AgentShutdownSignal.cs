using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using TimeGuard.Ipc.Protocol;

namespace TimeGuard.Setup.Interop;

/// <summary>
/// A cross-process request asking installed agent applications to shut down normally.
/// </summary>
public interface IAgentShutdownSignal : IDisposable
{
    bool TrySignal();
}

/// <summary>
/// Opens or creates the agent shutdown event for an installer or uninstaller operation.
/// </summary>
public interface IAgentShutdownSignalFactory
{
    IAgentShutdownSignal? TryOpenOrCreate(string installDirectory);
}

/// <summary>
/// Creates the system-wide manual-reset shutdown event. Only administrators and SYSTEM
/// can signal it; authenticated users may open it for waiting with synchronize access.
/// Requires verification on a Windows VM.
/// </summary>
public sealed class WindowsAgentShutdownSignalFactory : IAgentShutdownSignalFactory
{
    private readonly string? _eventNameOverride;

    public WindowsAgentShutdownSignalFactory()
    {
    }

    internal WindowsAgentShutdownSignalFactory(string eventName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        _eventNameOverride = eventName;
    }

    public IAgentShutdownSignal? TryOpenOrCreate(string installDirectory)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var eventName = _eventNameOverride
                ?? AgentLifecycleProtocol.GetShutdownRequestEventName(installDirectory);
            EventWaitHandle signal;
            try
            {
                signal = EventWaitHandleAcl.OpenExisting(
                    eventName,
                    EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize);
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                signal = EventWaitHandleAcl.Create(
                    initialState: false,
                    EventResetMode.ManualReset,
                    eventName,
                    out _,
                    CreateSecurity());
            }

            return new WindowsAgentShutdownSignal(signal);
        }
        catch (Exception ex)
        {
            // Graceful shutdown is an optimization; the caller still has the forced fallback.
            Debug.WriteLine(
                $"TimeGuard Setup: could not open or create the agent shutdown event: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static EventWaitHandleSecurity CreateSecurity()
    {
        var security = new EventWaitHandleSecurity();
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var authenticatedUsers = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);

        security.AddAccessRule(new EventWaitHandleAccessRule(
            system,
            EventWaitHandleRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new EventWaitHandleAccessRule(
            administrators,
            EventWaitHandleRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new EventWaitHandleAccessRule(
            authenticatedUsers,
            EventWaitHandleRights.Synchronize,
            AccessControlType.Allow));
        return security;
    }

    private sealed class WindowsAgentShutdownSignal : IAgentShutdownSignal
    {
        private EventWaitHandle? _signal;

        public WindowsAgentShutdownSignal(EventWaitHandle signal)
        {
            _signal = signal ?? throw new ArgumentNullException(nameof(signal));
        }

        public bool TrySignal()
        {
            var signal = _signal;
            if (signal is null)
            {
                return false;
            }

            try
            {
                signal.Set();
                return true;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        public void Dispose()
        {
            var signal = Interlocked.Exchange(ref _signal, null);
            if (signal is null)
            {
                return;
            }

            try
            {
                // Another process may still hold a wait handle to the event. Reset it
                // before closing our handle so a pinned event cannot stay signaled and
                // shut down future agent instances.
                signal.Reset();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                signal.Dispose();
            }
        }
    }
}
