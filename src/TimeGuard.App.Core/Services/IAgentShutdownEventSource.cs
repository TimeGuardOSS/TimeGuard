using System.Threading;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Opens the cross-process event that asks the agent application to shut down.
/// </summary>
public interface IAgentShutdownEventSource
{
    /// <summary>
    /// Returns a wait handle for the shutdown event, or <c>null</c> when the event
    /// does not exist yet or cannot be opened. The caller owns the returned handle.
    /// </summary>
    WaitHandle? TryOpen();
}
