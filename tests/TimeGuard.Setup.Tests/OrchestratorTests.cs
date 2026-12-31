using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Tests;

public sealed class OrchestratorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"tg-orch-tests-{Guid.NewGuid():N}");
    private readonly SetupPaths _paths;
    private readonly FakeLog _log = new();

    public OrchestratorTests()
    {
        Directory.CreateDirectory(_root);
        _paths = TestPayload.CreatePaths(_root);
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

    private InstallationOrchestrator CreateInstaller(
        FakeServiceManager services,
        FakeSystemIntegration system,
        FakeInstallationProbe probe,
        IPinSetter pinSetter,
        string version = "1.0.0",
        byte[]? payload = null)
    {
        payload ??= TestPayload.BuildZip(version, TestPayload.ValidAppFiles());
        return new InstallationOrchestrator(
            _paths,
            new FakePayloadSource(payload),
            new ZipPayloadExtractor(),
            new FileSystemInstaller(),
            services,
            system,
            probe,
            pinSetter,
            _log,
            new PinSetupService(maxAttempts: 3, delay: (_, _) => Task.CompletedTask));
    }

    [Fact]
    public async Task Install_Succeeds_WithPinDesktopShortcutAndProgress()
    {
        var services = new FakeServiceManager();
        var system = new FakeSystemIntegration();
        var probe = new FakeInstallationProbe();
        var pinSetter = new FakePinSetter(PinSetupResult.Success());
        var orchestrator = CreateInstaller(services, system, probe, pinSetter);
        var events = new List<SetupProgressEvent>();

        var result = await orchestrator.InstallAsync(
            new InstallRequest("1.0.0", "2468", CreateDesktopShortcut: true),
            new InlineProgress<SetupProgressEvent>(events.Add));

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.True(result.PinRequested);
        Assert.True(result.PinSet);
        Assert.False(result.RollbackAttempted);
        Assert.Equal(["2468"], pinSetter.ReceivedPins);
        Assert.DoesNotContain("2468", _log.AllText);
        Assert.DoesNotContain("2468", string.Join('\n', events.Select(e => e.Detail ?? string.Empty)));

        foreach (var file in SetupConstants.RequiredInstallFiles)
        {
            Assert.True(File.Exists(Path.Combine(_paths.InstallDirectory, file)), file);
        }

        Assert.True(File.Exists(Path.Combine(_paths.InstallDirectory, "sub", "helper.txt")));
        Assert.Equal(_paths.InstallDirectory, Assert.Single(system.AclDirectories));
        Assert.Equal(["register", "start:90"], services.Calls);
        Assert.Equal($"\"{_paths.ServiceExePath}\"", services.LastRegistration!.BinaryPath);
        Assert.Equal(SetupConstants.ServiceDisplayName, services.LastRegistration.DisplayName);
        Assert.Equal(SetupConstants.ServiceDescription, services.LastRegistration.Description);

        Assert.Contains(system.StoppedAgentDirectories, d => d == _paths.InstallDirectory);
        Assert.Equal(2, system.Shortcuts.Count);
        var startMenu = system.Shortcuts.Single(s => s.ShortcutPath == _paths.StartMenuShortcutPath);
        Assert.Equal(_paths.AppExePath, startMenu.TargetPath);
        Assert.Equal("--settings", startMenu.Arguments);
        Assert.Equal(_paths.InstallDirectory, startMenu.WorkingDirectory);
        Assert.Contains(system.Shortcuts, s => s.ShortcutPath == _paths.DesktopShortcutPath);

        var registration = Assert.Single(system.UninstallInfo);
        Assert.Equal("1.0.0", registration.DisplayVersion);
        Assert.Equal(_paths.InstallDirectory, registration.InstallLocation);
        Assert.Equal(_paths.UninstallerExePath, registration.UninstallerPath);

        Assert.NotEmpty(events);
        Assert.Equal(1, events[^1].OverallProgress, 3);
        foreach (var step in SetupSteps.Installation)
        {
            Assert.Contains(events, e => e.Step == step.Kind && e.Status == SetupStepStatus.Succeeded);
        }

        Assert.Empty(Directory.GetDirectories(_paths.TempDirectory, "workspace-*"));
    }

    [Fact]
    public async Task Install_WithoutPin_SkipsPinStep()
    {
        var services = new FakeServiceManager();
        var system = new FakeSystemIntegration();
        var probe = new FakeInstallationProbe();
        var pinSetter = new FakePinSetter();
        var orchestrator = CreateInstaller(services, system, probe, pinSetter);
        var events = new List<SetupProgressEvent>();

        var result = await orchestrator.InstallAsync(
            new InstallRequest("1.0.0", null, false),
            new InlineProgress<SetupProgressEvent>(events.Add));

        Assert.True(result.Succeeded);
        Assert.False(result.PinRequested);
        Assert.False(result.PinSet);
        Assert.Equal(0, pinSetter.Calls);
        Assert.Contains(events, e => e.Step == SetupStepKind.SetPin && e.Status == SetupStepStatus.Skipped);
        Assert.Single(system.Shortcuts);
    }

    [Fact]
    public async Task Install_PinFailure_IsWarningNotFailure()
    {
        var services = new FakeServiceManager();
        var system = new FakeSystemIntegration();
        var pinSetter = new FakePinSetter(PinSetupResult.Failed("Доступ запрещён"));
        var orchestrator = CreateInstaller(services, system, new FakeInstallationProbe(), pinSetter);
        var events = new List<SetupProgressEvent>();

        var result = await orchestrator.InstallAsync(
            new InstallRequest("1.0.0", "2468", false),
            new InlineProgress<SetupProgressEvent>(events.Add));

        Assert.True(result.Succeeded);
        Assert.True(result.PinRequested);
        Assert.False(result.PinSet);
        Assert.Contains("Доступ запрещён", result.PinMessage);
        Assert.Contains(events, e => e.Step == SetupStepKind.SetPin && e.Status == SetupStepStatus.Warning);
        Assert.True(File.Exists(Path.Combine(_paths.InstallDirectory, SetupConstants.ServiceExeFileName)));
    }

    [Fact]
    public async Task Install_ExistingPin_IsNotOverwritten()
    {
        var services = new FakeServiceManager();
        var system = new FakeSystemIntegration();
        var probe = new FakeInstallationProbe
        {
            State = new ExistingInstallation(true, true, "0.9.0", PinSet: true),
        };
        var pinSetter = new FakePinSetter();
        var orchestrator = CreateInstaller(services, system, probe, pinSetter);
        var events = new List<SetupProgressEvent>();

        var result = await orchestrator.InstallAsync(
            new InstallRequest("1.0.0", "2468", false),
            new InlineProgress<SetupProgressEvent>(events.Add));

        Assert.True(result.Succeeded);
        Assert.Equal(0, pinSetter.Calls);
        Assert.False(result.PinSet);
        Assert.Contains("уже задан", result.PinMessage);
        Assert.Contains(events, e => e.Step == SetupStepKind.SetPin && e.Status == SetupStepStatus.Skipped);
    }

    [Fact]
    public async Task Install_Update_StopsExistingService_AndPreservesData()
    {
        var services = new FakeServiceManager { ServiceExists = true };
        var system = new FakeSystemIntegration { RegisteredVersion = "0.9.0" };
        var probe = new FakeInstallationProbe
        {
            State = new ExistingInstallation(true, true, "0.9.0", PinSet: false),
        };
        Directory.CreateDirectory(_paths.DataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_paths.DataDirectory, "settings.json"), "{}");
        var orchestrator = CreateInstaller(services, system, probe, new FakePinSetter(), version: "1.0.0");

        var result = await orchestrator.InstallAsync(new InstallRequest("1.0.0", null, false));

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(["stop:30", "register", "start:90"], services.Calls);
        Assert.True(File.Exists(Path.Combine(_paths.DataDirectory, "settings.json")));
    }

    [Fact]
    public async Task Install_FailureAfterRegistration_RollsBackServiceFilesAndRegistry()
    {
        var services = new FakeServiceManager { FailStart = true };
        var system = new FakeSystemIntegration();
        var pinSetter = new FakePinSetter();
        var orchestrator = CreateInstaller(services, system, new FakeInstallationProbe(), pinSetter);
        var events = new List<SetupProgressEvent>();

        var result = await orchestrator.InstallAsync(
            new InstallRequest("1.0.0", "2468", false),
            new InlineProgress<SetupProgressEvent>(events.Add));

        Assert.False(result.Succeeded);
        Assert.True(result.RollbackAttempted);
        Assert.Contains("Служба не запустилась", result.ErrorMessage);
        Assert.Equal(["register", "start:90", "stop:30", "delete:15"], services.Calls);
        Assert.False(Directory.Exists(_paths.InstallDirectory));
        Assert.Null(system.RegisteredVersion);
        Assert.Empty(system.Shortcuts);
        Assert.Equal(0, pinSetter.Calls);
        Assert.Contains(events, e => e.Step == SetupStepKind.StartService && e.Status == SetupStepStatus.Failed);
        Assert.Empty(Directory.GetDirectories(_paths.TempDirectory, "workspace-*"));
    }

    [Fact]
    public async Task Install_InvalidPayload_FailsWithoutRollback()
    {
        var services = new FakeServiceManager();
        var system = new FakeSystemIntegration();
        var orchestrator = CreateInstaller(
            services,
            system,
            new FakeInstallationProbe(),
            new FakePinSetter(),
            payload: "not a zip"u8.ToArray());

        var result = await orchestrator.InstallAsync(new InstallRequest("1.0.0", null, false));

        Assert.False(result.Succeeded);
        Assert.False(result.RollbackAttempted);
        Assert.Empty(services.Calls);
        Assert.False(Directory.Exists(_paths.InstallDirectory));
        Assert.Empty(Directory.GetDirectories(_paths.TempDirectory, "workspace-*"));
    }

    [Fact]
    public async Task Uninstall_KeepData_RemovesServiceShortcutsRegistryAndSchedulesCleanup()
    {
        var services = new FakeServiceManager { ServiceExists = true };
        var system = new FakeSystemIntegration();
        Directory.CreateDirectory(_paths.InstallDirectory);
        await File.WriteAllTextAsync(Path.Combine(_paths.InstallDirectory, "TimeGuardSvc.exe"), "x");
        Directory.CreateDirectory(_paths.DataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_paths.DataDirectory, "settings.json"), "{}");
        var orchestrator = new UninstallationOrchestrator(
            _paths,
            services,
            system,
            new FileSystemInstaller(),
            _log,
            expectedDataDirectory: _paths.DataDirectory);
        var events = new List<SetupProgressEvent>();

        var result = await orchestrator.UninstallAsync(
            new UninstallRequest(RemoveData: false),
            new InlineProgress<SetupProgressEvent>(events.Add));

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(["stop:30", "delete:15"], services.Calls);
        Assert.Contains(_paths.InstallDirectory, system.StoppedAgentDirectories);
        Assert.Contains(_paths.StartMenuShortcutPath, system.DeletedShortcuts);
        Assert.Contains(_paths.DesktopShortcutPath, system.DeletedShortcuts);
        Assert.Equal(1, system.UnregisterCalls);
        Assert.True(File.Exists(Path.Combine(_paths.DataDirectory, "settings.json")));
        Assert.Equal([_paths.InstallDirectory], system.ScheduledDeletions);
        Assert.True(Directory.Exists(_paths.InstallDirectory));
        Assert.Contains(events, e => e.Step == SetupStepKind.RemoveData && e.Status == SetupStepStatus.Skipped);
        Assert.Contains(events, e => e.Step == SetupStepKind.ScheduleFileCleanup && e.Status == SetupStepStatus.Succeeded);
    }

    [Fact]
    public async Task Uninstall_RemoveData_DeletesExactDataDirectory()
    {
        var services = new FakeServiceManager { ServiceExists = true };
        var system = new FakeSystemIntegration();
        Directory.CreateDirectory(_paths.InstallDirectory);
        Directory.CreateDirectory(_paths.DataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_paths.DataDirectory, "pin.json"), "{}");
        var orchestrator = new UninstallationOrchestrator(
            _paths,
            services,
            system,
            new FileSystemInstaller(),
            _log,
            expectedDataDirectory: _paths.DataDirectory);

        var result = await orchestrator.UninstallAsync(new UninstallRequest(RemoveData: true));

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.False(Directory.Exists(_paths.DataDirectory));
        Assert.Equal([_paths.InstallDirectory], system.ScheduledDeletions);
    }

    [Fact]
    public async Task Uninstall_Rejects_MismatchedDataDirectory()
    {
        var services = new FakeServiceManager { ServiceExists = false };
        var system = new FakeSystemIntegration();
        Directory.CreateDirectory(_paths.DataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_paths.DataDirectory, "settings.json"), "{}");
        var orchestrator = new UninstallationOrchestrator(
            _paths,
            services,
            system,
            new FileSystemInstaller(),
            _log,
            expectedDataDirectory: Path.Combine(_root, "OtherData"));

        var result = await orchestrator.UninstallAsync(new UninstallRequest(RemoveData: true));

        Assert.False(result.Succeeded);
        Assert.Contains("Отказ удаления данных", result.ErrorMessage);
        Assert.True(File.Exists(Path.Combine(_paths.DataDirectory, "settings.json")));
    }

    [Fact]
    public async Task Uninstall_NoService_SkipsServiceSteps_AndMissingInstallDir()
    {
        var services = new FakeServiceManager { ServiceExists = false };
        var system = new FakeSystemIntegration();
        var orchestrator = new UninstallationOrchestrator(
            _paths,
            services,
            system,
            new FileSystemInstaller(),
            _log,
            expectedDataDirectory: _paths.DataDirectory);
        var events = new List<SetupProgressEvent>();

        var result = await orchestrator.UninstallAsync(
            new UninstallRequest(RemoveData: false),
            new InlineProgress<SetupProgressEvent>(events.Add));

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Empty(services.Calls);
        Assert.Empty(system.ScheduledDeletions);
        Assert.Contains(events, e => e.Step == SetupStepKind.StopService && e.Status == SetupStepStatus.Skipped);
        Assert.Contains(events, e => e.Step == SetupStepKind.DeleteService && e.Status == SetupStepStatus.Skipped);
        Assert.Contains(events, e => e.Step == SetupStepKind.ScheduleFileCleanup && e.Status == SetupStepStatus.Skipped);
    }
}
