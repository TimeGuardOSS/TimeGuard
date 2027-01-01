using System.Security.Cryptography;
using System.Text;

namespace TimeGuard.Ipc.Protocol;

/// <summary>
/// Cross-process coordination names for the agent application lifecycle.
/// The shutdown event is scoped to one installation directory and created only
/// while the installer or uninstaller is stopping agent processes. Setup resets
/// the event before releasing its handle so surviving external handles cannot
/// keep future agent instances shut down.
/// </summary>
public static class AgentLifecycleProtocol
{
    private const string ShutdownRequestPrefix =
        @"Global\TimeGuard.Agent.ShutdownRequest.";

    public static string GetShutdownRequestEventName(string installDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDirectory))
            .ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return ShutdownRequestPrefix + Convert.ToHexString(hash.AsSpan(0, 16));
    }
}
