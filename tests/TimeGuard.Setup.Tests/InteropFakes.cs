using Microsoft.Win32;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;
using TimeGuard.Setup.Interop;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Setup.Tests;

internal sealed class FakeProcessRunner : IProcessRunner
{
    public List<(string FileName, IReadOnlyList<string> Arguments)> Calls { get; } = [];

    public Func<string, IReadOnlyList<string>, ProcessResult> Handler { get; set; } =
        (_, _) => new ProcessResult(0, string.Empty, string.Empty);

    public Task<ProcessResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        Calls.Add((fileName, arguments.ToList()));
        return Task.FromResult(Handler(fileName, arguments));
    }

    public ProcessResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout)
    {
        Calls.Add((fileName, arguments.ToList()));
        return Handler(fileName, arguments);
    }
}

internal sealed class FakeHiddenProcessLauncher : IHiddenProcessLauncher
{
    public List<(string FileName, IReadOnlyList<string> Arguments)> Calls { get; } = [];

    public Exception? ThrowOnStart { get; set; }

    public void StartHidden(string fileName, IReadOnlyList<string> arguments)
    {
        Calls.Add((fileName, arguments.ToList()));
        if (ThrowOnStart is not null)
        {
            throw ThrowOnStart;
        }
    }
}

internal sealed class FakeShortcutWriter : IShortcutWriter
{
    public List<ShortcutDefinition> Created { get; } = [];

    public void Create(ShortcutDefinition definition) => Created.Add(definition);
}

internal sealed class FakeRegistryOperations : IRegistryOperations
{
    public Dictionary<string, object> Values { get; } = new(StringComparer.Ordinal);

    public List<RegistryValue> Writes { get; } = [];

    public List<string> DeletedKeys { get; } = [];

    public void WriteValues(string subKeyPath, IReadOnlyList<RegistryValue> values)
    {
        Writes.AddRange(values);
        foreach (var value in values)
        {
            Values[value.Name] = value.Value;
        }
    }

    public string? ReadString(string subKeyPath, string valueName) =>
        Values.TryGetValue(valueName, out var value) ? value as string : null;

    public void DeleteKey(string subKeyPath)
    {
        DeletedKeys.Add(subKeyPath);
        Values.Clear();
    }
}

internal sealed class FakeAgentProcessApi : IAgentProcessApi
{
    public List<AgentProcessInfo> Processes { get; } = [];
    public List<int> Killed { get; } = [];
    public List<(int Id, TimeSpan Timeout)> Waited { get; } = [];
    public Func<int, TimeSpan, CancellationToken, Task<bool>>? WaitForExitHandler { get; set; }

    public IReadOnlyList<AgentProcessInfo> FindAgentProcesses() => Processes;

    public void Kill(int processId) => Killed.Add(processId);

    public Task<bool> WaitForExitAsync(
        int processId,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        Waited.Add((processId, timeout));
        return WaitForExitHandler?.Invoke(processId, timeout, cancellationToken)
            ?? Task.FromResult(false);
    }
}

internal sealed class FakeAgentShutdownSignal : IAgentShutdownSignal
{
    public int SignalCalls { get; private set; }
    public bool Disposed { get; private set; }
    public bool SignalResult { get; set; } = true;

    public bool TrySignal()
    {
        SignalCalls++;
        return !Disposed && SignalResult;
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeAgentShutdownSignalFactory : IAgentShutdownSignalFactory
{
    public int Calls { get; private set; }
    public string? LastInstallDirectory { get; private set; }
    public bool ReturnNull { get; set; }
    public bool ThrowOnOpen { get; set; }
    public FakeAgentShutdownSignal Signal { get; } = new();

    public IAgentShutdownSignal? TryOpenOrCreate(string installDirectory)
    {
        Calls++;
        LastInstallDirectory = installDirectory;
        if (ThrowOnOpen)
        {
            throw new IOException("shutdown event unavailable");
        }

        return ReturnNull ? null : Signal;
    }
}

internal sealed class FakeCleanupScheduler : ICleanupScriptScheduler
{
    public List<(string InstallDirectory, string LogPath, int ProcessId)> Calls { get; } = [];

    public void Schedule(string installDirectory, string logPath, int processId) =>
        Calls.Add((installDirectory, logPath, processId));
}

internal sealed class FakeSetupEnvironmentProbe : ISetupEnvironmentProbe
{
    public bool Is64BitOperatingSystem { get; set; } = true;
    public bool Is64BitProcess { get; set; } = true;
    public bool IsAdministrator { get; set; } = true;
}

internal sealed class FakeIpcSender : IIpcRequestSender
{
    public Func<IpcRequest, IpcResponse>? Handler { get; set; }
    public Exception? ExceptionToThrow { get; set; }
    public List<IpcRequest> Requests { get; } = [];

    public Task<IpcResponse> SendAsync(IpcRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        if (ExceptionToThrow is not null)
        {
            throw ExceptionToThrow;
        }

        return Task.FromResult(Handler?.Invoke(request) ?? IpcResponse.Accepted());
    }
}

internal static class InteropTestFactory
{
    public static (WindowsSystemIntegration Integration, FakeProcessRunner Runner, FakeShortcutWriter Shortcuts,
        FakeRegistryOperations Registry, FakeAgentProcessApi Agents, FakeCleanupScheduler Cleanup, WindowsUninstallRegistry UninstallRegistry)
        CreateSystemIntegration()
    {
        var runner = new FakeProcessRunner();
        var shortcuts = new FakeShortcutWriter();
        var registryOps = new FakeRegistryOperations();
        var uninstallRegistry = new WindowsUninstallRegistry(registryOps);
        var agents = new FakeAgentProcessApi();
        var cleanup = new FakeCleanupScheduler();
        var integration = new WindowsSystemIntegration(
            runner,
            shortcuts,
            uninstallRegistry,
            new AgentProcessStopper(
                agents,
                TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(5),
                new FakeAgentShutdownSignalFactory()),
            cleanup,
            "C:\\Windows\\System32\\icacls.exe");
        return (integration, runner, shortcuts, registryOps, agents, cleanup, uninstallRegistry);
    }
}
