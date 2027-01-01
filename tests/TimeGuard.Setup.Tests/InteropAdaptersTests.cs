using System.Security.AccessControl;
using System.Text;
using Microsoft.Win32;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Protocol;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;
using TimeGuard.Setup.Interop;

namespace TimeGuard.Setup.Tests;

public sealed class InteropAdaptersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"tg-interop-tests-{Guid.NewGuid():N}");

    public InteropAdaptersTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task ApplyInstallAcl_UsesExactIcaclsCommands()
    {
        var (integration, runner, _, _, _, _, _) = InteropTestFactory.CreateSystemIntegration();
        var installDir = Path.Combine(_root, "Program Files", "TimeGuard");
        var log = new FakeLog();

        await integration.ApplyInstallAclAsync(installDir, log);

        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal("C:\\Windows\\System32\\icacls.exe", runner.Calls[0].FileName);
        Assert.Equal(
            [
                installDir,
                "/inheritance:r",
                "/grant:r",
                "*S-1-5-18:(OI)(CI)F",
                "*S-1-5-32-544:(OI)(CI)F",
                "*S-1-5-32-545:(OI)(CI)RX",
            ],
            runner.Calls[0].Arguments);
        Assert.Equal(
            [Path.Combine(installDir, "*"), "/reset", "/T", "/C"],
            runner.Calls[1].Arguments);
        Assert.NotEmpty(log.AllText);
    }

    [Fact]
    public async Task ApplyInstallAcl_ThrowsWithExitCodeAndDetails()
    {
        var (integration, runner, _, _, _, _, _) = InteropTestFactory.CreateSystemIntegration();
        runner.Handler = (_, _) => new ProcessResult(5, "", "Access is denied.");

        var ex = await Assert.ThrowsAsync<SetupOperationException>(() =>
            integration.ApplyInstallAclAsync(Path.Combine(_root, "TimeGuard"), new FakeLog()));
        Assert.Contains("кодом 5", ex.Message);
        Assert.Contains("Access is denied", ex.Message);
    }

    [Fact]
    public async Task ShortcutsAndRegistry_AreMappedAndDeleted()
    {
        var (integration, _, shortcuts, registryOps, _, _, _) = InteropTestFactory.CreateSystemIntegration();
        var log = new FakeLog();
        var definition = new ShortcutDefinition(
            Path.Combine(_root, "StartMenu.lnk"),
            @"C:\Program Files\TimeGuard\TimeGuard.App.exe",
            "--settings",
            @"C:\Program Files\TimeGuard",
            "Настройки TimeGuard");

        await integration.CreateShortcutAsync(definition, log);
        Assert.Equal(definition, Assert.Single(shortcuts.Created));

        var existing = Path.Combine(_root, "delete-me.lnk");
        await File.WriteAllTextAsync(existing, "x");
        integration.DeleteShortcut(existing, log);
        Assert.False(File.Exists(existing));
        integration.DeleteShortcut(Path.Combine(_root, "missing.lnk"), log);

        var info = new UninstallRegistrationInfo(
            "TimeGuard",
            "1.2.3",
            "TimeGuard",
            @"C:\Program Files\TimeGuard",
            @"C:\Program Files\TimeGuard\TimeGuard.App.exe",
            @"C:\Program Files\TimeGuard\TimeGuardUninstall.exe");

        await integration.RegisterUninstallAsync(info, log);
        Assert.Equal("1.2.3", integration.GetRegisteredVersion());
        Assert.Equal("TimeGuard", registryOps.Values["DisplayName"]);
        Assert.Equal("1.2.3", registryOps.Values["DisplayVersion"]);
        Assert.Equal("TimeGuard", registryOps.Values["Publisher"]);
        Assert.Equal(@"C:\Program Files\TimeGuard", registryOps.Values["InstallLocation"]);
        Assert.Equal(@"C:\Program Files\TimeGuard\TimeGuard.App.exe,0", registryOps.Values["DisplayIcon"]);
        Assert.Equal("\"C:\\Program Files\\TimeGuard\\TimeGuardUninstall.exe\"", registryOps.Values["UninstallString"]);
        Assert.Equal(
            "\"C:\\Program Files\\TimeGuard\\TimeGuardUninstall.exe\" --quiet --keep-data",
            registryOps.Values["QuietUninstallString"]);
        Assert.Equal(1, registryOps.Values["NoModify"]);
        Assert.Equal(1, registryOps.Values["NoRepair"]);
        Assert.Equal(2, registryOps.Writes.Count(v => v.Kind == RegistryValueKind.DWord));
        Assert.All(
            registryOps.Writes.Where(v => v.Kind == RegistryValueKind.DWord),
            v => Assert.Equal(1, v.Value));

        await integration.UnregisterUninstallAsync(log);
        Assert.Null(integration.GetRegisteredVersion());
        Assert.Equal([SetupConstants.UninstallRegistrySubKey], registryOps.DeletedKeys);
    }

    [Fact]
    public async Task StopAgentProcesses_KillsOnlyMatchingInstallDirectory_WhenGracefulExitTimesOut()
    {
        var (integration, _, _, _, agents, _, _) = InteropTestFactory.CreateSystemIntegration();
        var installDir = Path.Combine(_root, "Program Files", "TimeGuard");
        var matchingPath = Path.Combine(installDir, "TimeGuard.App.exe");
        var otherPath = Path.Combine(_root, "Other", "TimeGuard.App.exe");
        agents.Processes.AddRange(
        [
            new AgentProcessInfo(101, matchingPath),
            new AgentProcessInfo(102, otherPath),
            new AgentProcessInfo(103, null),
            new AgentProcessInfo(104, matchingPath.ToUpperInvariant()),
        ]);

        await integration.StopAgentProcessesAsync(installDir, new FakeLog());

        Assert.Equal([101, 104], agents.Killed);
        Assert.Equal(4, agents.Waited.Count);
        Assert.All(
            agents.Waited.Take(2),
            w => Assert.InRange(w.Timeout, TimeSpan.Zero, TimeSpan.FromSeconds(5)));
        Assert.All(
            agents.Waited.Skip(2),
            w => Assert.Equal(TimeSpan.FromSeconds(5), w.Timeout));
    }

    [Fact]
    public void Shutdown_event_names_are_scoped_to_the_installation_directory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var first = AgentLifecycleProtocol.GetShutdownRequestEventName(
            @"C:\Program Files\TimeGuard");
        var same = AgentLifecycleProtocol.GetShutdownRequestEventName(
            @"c:\program files\timeguard\");
        var other = AgentLifecycleProtocol.GetShutdownRequestEventName(
            @"C:\Program Files\OtherTimeGuard");

        Assert.StartsWith(@"Global\TimeGuard.Agent.ShutdownRequest.", first);
        Assert.Equal(first, same);
        Assert.NotEqual(first, other);
    }

    [Fact]
    public void WindowsAgentShutdownSignal_CanBeOpenedForWaitingAndSignaled()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var name = $@"Local\TimeGuard.Setup.Tests.{Guid.NewGuid():N}";
        using var signal = new WindowsAgentShutdownSignalFactory(name)
            .TryOpenOrCreate(Path.Combine(_root, "TimeGuard"));
        Assert.NotNull(signal);

        var opened = EventWaitHandleAcl.TryOpenExisting(
            name,
            EventWaitHandleRights.Synchronize,
            out var waitHandle);
        Assert.True(opened);
        using var openedHandle = waitHandle!;
        Assert.False(openedHandle.WaitOne(0));

        Assert.True(signal!.TrySignal());
        Assert.True(openedHandle.WaitOne(0));

        // A standard user can keep an opened wait handle alive. Resetting before
        // disposal prevents it from blocking future agent instances.
        signal.Dispose();
        Assert.False(openedHandle.WaitOne(0));
    }

    [Fact]
    public async Task StopAgentProcesses_RequestsGracefulExitBeforeForcedTermination()
    {
        var api = new FakeAgentProcessApi();
        var signals = new FakeAgentShutdownSignalFactory();
        var installDir = Path.Combine(_root, "Program Files", "TimeGuard");
        var matchingPath = Path.Combine(installDir, "TimeGuard.App.exe");
        api.Processes.Add(new AgentProcessInfo(201, matchingPath));
        api.WaitForExitHandler = (_, _, _) => Task.FromResult(true);
        var stopper = new AgentProcessStopper(
            api,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            signals);
        var log = new FakeLog();

        await stopper.StopAsync(installDir, log);

        Assert.Equal(1, signals.Calls);
        Assert.Equal(installDir, signals.LastInstallDirectory);
        Assert.Equal(1, signals.Signal.SignalCalls);
        Assert.True(signals.Signal.Disposed);
        Assert.Empty(api.Killed);
        Assert.Single(api.Waited);
        Assert.Contains("graceful shutdown request", log.AllText);
    }

    [Fact]
    public async Task StopAgentProcesses_ForcesOnlyProcessesThatMissTheGracefulDeadline()
    {
        var api = new FakeAgentProcessApi();
        var signals = new FakeAgentShutdownSignalFactory();
        var installDir = Path.Combine(_root, "Program Files", "TimeGuard");
        var matchingPath = Path.Combine(installDir, "TimeGuard.App.exe");
        api.Processes.AddRange(
        [
            new AgentProcessInfo(301, matchingPath),
            new AgentProcessInfo(302, matchingPath),
        ]);
        api.WaitForExitHandler = (processId, _, _) =>
            Task.FromResult(processId == 301);
        var stopper = new AgentProcessStopper(
            api,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            signals);
        var log = new FakeLog();

        await stopper.StopAsync(installDir, log);

        Assert.Equal([302], api.Killed);
        Assert.Equal(3, api.Waited.Count);
        Assert.Equal(1, signals.Signal.SignalCalls);
        Assert.True(signals.Signal.Disposed);
        Assert.Contains("PID 301", log.AllText);
        Assert.Contains("forcing termination", log.AllText);
    }

    [Fact]
    public async Task StopAgentProcesses_FallsBackWhenSignalCannotBeSet()
    {
        var api = new FakeAgentProcessApi();
        var signals = new FakeAgentShutdownSignalFactory();
        signals.Signal.SignalResult = false;
        var installDir = Path.Combine(_root, "Program Files", "TimeGuard");
        api.Processes.Add(new AgentProcessInfo(
            303,
            Path.Combine(installDir, "TimeGuard.App.exe")));
        var stopper = new AgentProcessStopper(
            api,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            signals);

        await stopper.StopAsync(installDir, new FakeLog());

        Assert.Equal([303], api.Killed);
        Assert.Single(api.Waited);
        Assert.True(signals.Signal.Disposed);
    }

    [Fact]
    public async Task StopAgentProcesses_FallsBackWhenShutdownSignalCannotBeOpened()
    {
        var api = new FakeAgentProcessApi();
        var signals = new FakeAgentShutdownSignalFactory { ThrowOnOpen = true };
        var installDir = Path.Combine(_root, "Program Files", "TimeGuard");
        api.Processes.Add(new AgentProcessInfo(
            304,
            Path.Combine(installDir, "TimeGuard.App.exe")));
        var stopper = new AgentProcessStopper(
            api,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            signals);
        var log = new FakeLog();

        await stopper.StopAsync(installDir, log);

        Assert.Equal([304], api.Killed);
        Assert.Single(api.Waited);
        Assert.Contains("Graceful agent shutdown failed", log.AllText);
    }

    [Fact]
    public async Task StopAgentProcesses_CancellationDuringGracefulWaitDisposesSignalAndDoesNotKill()
    {
        var api = new FakeAgentProcessApi();
        var signals = new FakeAgentShutdownSignalFactory();
        var installDir = Path.Combine(_root, "Program Files", "TimeGuard");
        api.Processes.Add(new AgentProcessInfo(
            305,
            Path.Combine(installDir, "TimeGuard.App.exe")));
        using var cancellation = new CancellationTokenSource();
        api.WaitForExitHandler = (_, _, _) =>
        {
            cancellation.Cancel();
            return Task.FromResult(false);
        };
        var stopper = new AgentProcessStopper(
            api,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            signals);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => stopper.StopAsync(installDir, new FakeLog(), cancellation.Token));

        Assert.Empty(api.Killed);
        Assert.True(signals.Signal.Disposed);
    }

    [Fact]
    public async Task StopAgentProcesses_FallsBackWhenGracefulSignalIsUnavailable()
    {
        var api = new FakeAgentProcessApi();
        var signals = new FakeAgentShutdownSignalFactory { ReturnNull = true };
        var installDir = Path.Combine(_root, "Program Files", "TimeGuard");
        var matchingPath = Path.Combine(installDir, "TimeGuard.App.exe");
        api.Processes.Add(new AgentProcessInfo(202, matchingPath));
        var stopper = new AgentProcessStopper(
            api,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            signals);
        var log = new FakeLog();

        await stopper.StopAsync(installDir, log);

        Assert.Equal([202], api.Killed);
        Assert.Single(api.Waited);
        Assert.Contains("Graceful agent shutdown is unavailable", log.AllText);
    }

    [Fact]
    public async Task StopAgentProcesses_DoesNotCreateShutdownSignalWithoutMatchingProcesses()
    {
        var api = new FakeAgentProcessApi();
        var signals = new FakeAgentShutdownSignalFactory();
        var installDir = Path.Combine(_root, "Program Files", "TimeGuard");
        api.Processes.Add(new AgentProcessInfo(
            203,
            Path.Combine(_root, "Other", "TimeGuard.App.exe")));
        var stopper = new AgentProcessStopper(
            api,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            signals);

        await stopper.StopAsync(installDir, new FakeLog());

        Assert.Equal(0, signals.Calls);
        Assert.Empty(api.Killed);
    }

    [Fact]
    public async Task ScheduleInstallDirectoryDeletion_DelegatesToScheduler()
    {
        var (integration, _, _, _, _, cleanup, _) = InteropTestFactory.CreateSystemIntegration();
        var log = new FakeLog { FilePath = "/tmp/setup.log" };
        var installDir = Path.Combine(_root, "TimeGuard");

        await Task.CompletedTask;
        integration.ScheduleInstallDirectoryDeletion(installDir, log);

        var call = Assert.Single(cleanup.Calls);
        Assert.Equal(installDir, call.InstallDirectory);
        Assert.Equal("/tmp/setup.log", call.LogPath);
        Assert.Equal(Environment.ProcessId, call.ProcessId);
    }

    [Fact]
    public void CleanupScriptScheduler_WritesBomScriptAndStartsHiddenPowerShell()
    {
        var tempDir = Path.Combine(_root, "temp");
        var launcher = new FakeHiddenProcessLauncher();
        var scheduler = new WindowsCleanupScriptScheduler(
            tempDir,
            @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
            launcher);
        var installDir = Path.Combine(_root, "Install Dir");
        var logPath = Path.Combine(_root, "logs", "uninstall.log");

        scheduler.Schedule(installDir, logPath, 4321);

        var call = Assert.Single(launcher.Calls);
        Assert.Equal(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", call.FileName);
        Assert.Contains("-NoProfile", call.Arguments);
        Assert.Contains("-NonInteractive", call.Arguments);
        Assert.Contains("-ExecutionPolicy", call.Arguments);
        Assert.Contains("Bypass", call.Arguments);
        Assert.Contains("-WindowStyle", call.Arguments);
        Assert.Contains("Hidden", call.Arguments);

        var fileIndex = call.Arguments.ToList().IndexOf("-File");
        Assert.True(fileIndex >= 0);
        var scriptPath = call.Arguments[fileIndex + 1];
        Assert.StartsWith(tempDir, scriptPath);
        Assert.EndsWith(".ps1", scriptPath);
        Assert.True(File.Exists(scriptPath));
        var bytes = File.ReadAllBytes(scriptPath);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var script = Encoding.UTF8.GetString(bytes);
        Assert.StartsWith("param(", script);
        Assert.Contains("Remove-Item -LiteralPath $Directory -Recurse -Force", script);

        Assert.Equal("4321", call.Arguments[call.Arguments.ToList().IndexOf("-ProcessId") + 1]);
        Assert.Equal(Path.GetFullPath(installDir), call.Arguments[call.Arguments.ToList().IndexOf("-Directory") + 1]);
        Assert.Equal(logPath, call.Arguments[call.Arguments.ToList().IndexOf("-LogPath") + 1]);
    }

    [Fact]
    public void CleanupScriptScheduler_RemovesScriptIfLaunchFails()
    {
        var tempDir = Path.Combine(_root, "temp");
        var launcher = new FakeHiddenProcessLauncher
        {
            ThrowOnStart = new SetupOperationException("не удалось запустить powershell"),
        };
        var scheduler = new WindowsCleanupScriptScheduler(tempDir, "powershell.exe", launcher);

        Assert.Throws<SetupOperationException>(() =>
            scheduler.Schedule(Path.Combine(_root, "TimeGuard"), "/tmp/u.log", 1));
        Assert.Empty(Directory.GetFiles(tempDir, "*.ps1"));
    }

    [Fact]
    public async Task IpcPinSetter_MapsResponsesAndErrors_WithoutLeakingPin()
    {
        var sender = new FakeIpcSender();
        var setter = new IpcPinSetter(sender);
        var log = new FakeLog();

        sender.Handler = _ => IpcResponse.Accepted();
        var success = await setter.SetInitialPinAsync("2468", log);
        Assert.True(success.Succeeded);
        var request = Assert.IsType<SetPinRequest>(Assert.Single(sender.Requests));
        Assert.Equal("2468", request.NewPin);
        Assert.Null(request.CurrentPin);
        Assert.DoesNotContain("2468", log.AllText);

        sender.Handler = _ => IpcResponse.Error("access-denied", "Требуются права администратора.");
        var denied = await setter.SetInitialPinAsync("2468", log);
        Assert.False(denied.Succeeded);
        Assert.False(denied.Retryable);
        Assert.Contains("права администратора", denied.Message);
        Assert.DoesNotContain("2468", denied.Message!);

        sender.Handler = _ => IpcResponse.Error("storage-error", "Ошибка хранилища.");
        var storage = await setter.SetInitialPinAsync("2468", log);
        Assert.False(storage.Succeeded);
        Assert.True(storage.Retryable);

        sender.ExceptionToThrow = new TimeoutException("канал ещё не создан");
        var timeout = await setter.SetInitialPinAsync("2468", log);
        Assert.False(timeout.Succeeded);
        Assert.True(timeout.Retryable);
        Assert.Contains("канал ещё не создан", timeout.Message);

        sender.ExceptionToThrow = new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => setter.SetInitialPinAsync("2468", log));

        sender.ExceptionToThrow = null;
        var empty = await setter.SetInitialPinAsync(string.Empty, log);
        Assert.False(empty.Succeeded);
    }

    [Fact]
    public void Prerequisites_ValidateX64AndAdministrator()
    {
        SetupPrerequisites.EnsureSupported(new FakeSetupEnvironmentProbe());

        var not64 = new FakeSetupEnvironmentProbe { Is64BitOperatingSystem = false };
        var ex64 = Assert.Throws<SetupOperationException>(() => SetupPrerequisites.EnsureSupported(not64));
        Assert.Contains("64", ex64.Message);

        var notProcess64 = new FakeSetupEnvironmentProbe { Is64BitProcess = false };
        Assert.Throws<SetupOperationException>(() => SetupPrerequisites.EnsureSupported(notProcess64));

        var notAdmin = new FakeSetupEnvironmentProbe { IsAdministrator = false };
        var exAdmin = Assert.Throws<SetupOperationException>(() => SetupPrerequisites.EnsureSupported(notAdmin));
        Assert.Contains("администратора", exAdmin.Message);
    }
}
