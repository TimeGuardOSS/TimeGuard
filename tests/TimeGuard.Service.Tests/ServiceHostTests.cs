using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TimeGuard.Core;
using TimeGuard.Service.Agents;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Hosting;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Scheduling;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Updates;
using TimeGuard.Service.Tests.Agents;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Service.Tests.Monitoring;
using TimeGuard.Service.Tests.Telegram;
using TimeGuard.Service.Tests.Updates;

namespace TimeGuard.Service.Tests;

public sealed class ServiceHostTests
{
    private static ServiceHostOptions NewOptions() => new()
    {
        PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
        EnableAgentSupervisor = false,
        UpdateReleaseClient = new FakeUpdateReleaseClient(),
    };

    [Fact]
    public void CreateHost_RegistersProvidedPaths()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        using var host = ServiceHostFactory.CreateHost(Array.Empty<string>(), paths, NewOptions());

        Assert.Same(paths, host.Services.GetRequiredService<TimeGuardPaths>());
    }

    [Fact]
    public void CreateHost_RegistersStorageServices()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        using var host = ServiceHostFactory.CreateHost(Array.Empty<string>(), paths, NewOptions());

        var settingsStore = host.Services.GetRequiredService<ISettingsStore>();
        var stateStore = host.Services.GetRequiredService<IStateStore>();
        var telegramStore = host.Services.GetRequiredService<ITelegramSettingsStore>();
        var requestsStore = host.Services.GetRequiredService<IExtraTimeRequestsStore>();
        var notificationStore = host.Services.GetRequiredService<ITelegramNotificationStateStore>();
        var updateStateStore = host.Services.GetRequiredService<IUpdateStateStore>();
        Assert.IsType<SettingsStore>(settingsStore);
        Assert.IsType<StateStore>(stateStore);
        Assert.IsType<TelegramSettingsStore>(telegramStore);
        Assert.IsType<ExtraTimeRequestsStore>(requestsStore);
        Assert.IsType<TelegramNotificationStateStore>(notificationStore);
        Assert.IsType<UpdateStateStore>(updateStateStore);
        Assert.Equal(paths.SettingsFilePath, settingsStore.FilePath);
        Assert.Equal(paths.StateFilePath, stateStore.FilePath);
        Assert.Equal(paths.TelegramSettingsFilePath, telegramStore.FilePath);
        Assert.Equal(paths.ExtraTimeRequestsFilePath, requestsStore.FilePath);
        Assert.Equal(paths.TelegramNotificationStateFilePath, notificationStore.FilePath);
        Assert.Equal(paths.UpdateStateFilePath, updateStateStore.FilePath);
        Assert.IsType<UpdateOptions>(host.Services.GetRequiredService<UpdateOptions>());
        Assert.NotNull(host.Services.GetRequiredService<IUpdateCheckService>());
        Assert.NotNull(host.Services.GetRequiredService<UpdateCheckService>());
        Assert.IsType<FakeUpdateReleaseClient>(host.Services.GetRequiredService<IUpdateReleaseClient>());
        Assert.IsType<TelegramOptions>(host.Services.GetRequiredService<TelegramOptions>());
        Assert.IsType<TelegramBotClient>(host.Services.GetRequiredService<ITelegramBotClient>());
        Assert.IsType<TelegramBotService>(host.Services.GetRequiredService<ITelegramBotService>());
        Assert.NotNull(host.Services.GetRequiredService<IExtraTimeRequestService>());
        Assert.NotNull(host.Services.GetRequiredService<TelegramNotificationService>());
        Assert.NotNull(host.Services.GetRequiredService<StorageBootstrapper>());
    }

    [Fact]
    public void CreateHost_UsesProvidedTelegramBotClientForTests()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var client = new FakeTelegramBotClient();
        var options = new ServiceHostOptions
        {
            PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
            EnableAgentSupervisor = false,
            TelegramBotClient = client,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
        };

        using var host = ServiceHostFactory.CreateHost([], paths, options);

        Assert.Same(client, host.Services.GetRequiredService<ITelegramBotClient>());
    }

    [Fact]
    public void CreateHost_RejectsNullArgs()
    {
        Assert.Throws<ArgumentNullException>(() => ServiceHostFactory.CreateHost(null!));
    }

    [Fact]
    public async Task Host_StartAndStop_WritesLifecycleLogs()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        using (var host = ServiceHostFactory.CreateHost(Array.Empty<string>(), paths, NewOptions()))
        {
            await host.StartAsync();
            await host.StopAsync();
        }

        var logFile = Assert.Single(Directory.GetFiles(paths.LogsDirectory, "timeguard-*.log"));
        var content = await File.ReadAllTextAsync(logFile);

        Assert.Contains("Служба TimeGuardSvc запускается.", content);
        Assert.Contains("Служба TimeGuardSvc запущена.", content);
        Assert.Contains("Служба TimeGuardSvc останавливается.", content);
        Assert.Contains("Служба TimeGuardSvc остановлена.", content);
        Assert.Contains(paths.DataDirectory, content);
    }

    [Fact]
    public async Task Host_Start_CreatesStorageFilesAndLogsSummary()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        using (var host = ServiceHostFactory.CreateHost(Array.Empty<string>(), paths, NewOptions()))
        {
            await host.StartAsync();
            await host.StopAsync();
        }

        Assert.True(File.Exists(paths.SettingsFilePath));
        Assert.True(File.Exists(paths.StateFilePath));
        Assert.True(File.Exists(paths.PinFilePath));
        Assert.True(File.Exists(paths.TelegramSettingsFilePath));
        Assert.True(File.Exists(paths.ExtraTimeRequestsFilePath));
        Assert.True(File.Exists(paths.TelegramNotificationStateFilePath));
        Assert.True(File.Exists(paths.UpdateStateFilePath));

        var loaded = new SettingsStore(paths).LoadOrCreate();
        var logFile = Assert.Single(Directory.GetFiles(paths.LogsDirectory, "timeguard-*.log"));
        var content = await File.ReadAllTextAsync(logFile);

        Assert.Contains("Хранилище инициализировано", content);
        Assert.Contains("настройки созданы по умолчанию", content);
        Assert.Contains($"правил: {loaded.Value.AppRules.Count}", content);
        Assert.Contains(TimeGuardSettings.DefaultResetHour.ToString("00") + ":00", content);
        Assert.Contains("состояние создано по умолчанию", content);
        Assert.Contains("логический день: не инициализирован", content);
        Assert.Contains("PIN: не задан", content);
        Assert.Contains("Telegram: токен не задан", content);
        Assert.Contains("заявок в хранилище: 0", content);
    }

    [Fact]
    public async Task Host_Restart_LoadsExistingStorageAndPreservesChanges()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        using (var firstHost = ServiceHostFactory.CreateHost(Array.Empty<string>(), paths, NewOptions()))
        {
            await firstHost.StartAsync();
            await firstHost.StopAsync();
        }

        var settings = new SettingsStore(paths).LoadOrCreate().Value;
        settings.ResetHour = 5;
        new SettingsStore(paths).Save(settings);

        var state = new StateStore(paths).LoadOrCreate().Value;
        state.LogicalDay = "2026-12-25";
        state.SpentMs = 60_000;
        state.SpentByAppMs["C:\\APPS\\GAME.EXE"] = 60_000;
        new StateStore(paths).Save(state);

        using (var secondHost = ServiceHostFactory.CreateHost(Array.Empty<string>(), paths, NewOptions()))
        {
            await secondHost.StartAsync();
            await secondHost.StopAsync();
        }

        var logFile = Assert.Single(Directory.GetFiles(paths.LogsDirectory, "timeguard-*.log"));
        var content = await File.ReadAllTextAsync(logFile);

        Assert.Contains("настройки загружены с диска", content);
        Assert.Contains("сброс в 05:00", content);
        Assert.Contains("состояние загружено с диска", content);
        Assert.Contains("логический день: 2026-12-25", content);
        Assert.Contains("израсходовано мс: 60000", content);
        Assert.Contains("приложений: 1", content);
        Assert.Equal(5, new SettingsStore(paths).LoadOrCreate().Value.ResetHour);
    }

    [Fact]
    public void CreateHost_RejectsInvalidEnforcementAndSchedulingOptions()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    EnforcementOptions = new EnforcementOptions { CloseTimeout = TimeSpan.Zero },
                }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    SchedulingOptions = new SchedulingOptions { TickInterval = TimeSpan.Zero },
                }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    SchedulingOptions = new SchedulingOptions { StateSaveInterval = TimeSpan.Zero },
                }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    TelegramOptions = new TelegramOptions { LongPollTimeout = TimeSpan.Zero },
                }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    TelegramOptions = new TelegramOptions { MaxRequestsPerHour = 0 },
                }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    TelegramOptions = new TelegramOptions { CleanupInterval = TimeSpan.Zero },
                }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    UpdateOptions = new UpdateOptions { RequestTimeout = TimeSpan.Zero },
                }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    UpdateOptions = new UpdateOptions { RetryDelay = TimeSpan.Zero },
                }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    UpdateOptions = new UpdateOptions { MaxResponseBytes = 0 },
                }));
    }

    [Fact]
    public async Task Host_EnforcesForbiddenProcessThroughBackgroundTick()
    {
        const string forbidden = @"C:\Games\forbidden.exe";
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        var settings = TimeGuardSettings.CreateDefault();
        settings.AppRules.Add(AppRule.CreatePath(forbidden, AppStatus.Forbidden));
        new SettingsStore(paths).Save(settings);

        var child = new UserSessionInfo(1, @"TESTPC\Child", false, true, "S-1-5-21-1");
        var process = new RunningProcess(
            100,
            1,
            child.SessionId,
            forbidden,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            null,
            @"TESTPC\Child");
        var closeSignal = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var killSignal = new TaskCompletionSource<RunningProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closer = new FakeWindowCloser
        {
            Handler = pid =>
            {
                closeSignal.TrySetResult(pid);
                return new WindowCloseResult(1, 1, 0);
            },
        };
        var terminator = new FakeProcessTerminator
        {
            Handler = terminated =>
            {
                killSignal.TrySetResult(terminated);
                return new ProcessTerminationResult(ProcessTerminationOutcome.Terminated);
            },
        };
        var options = new ServiceHostOptions
        {
            PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
            EnableAgentSupervisor = false,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
            UserSessionProvider = new FakeUserSessionProvider { Sessions = [child] },
            ProcessSnapshotProvider = new FakeProcessSnapshotProvider { Processes = [process] },
            WindowCloser = closer,
            ProcessTerminator = terminator,
            EnforcementOptions = new EnforcementOptions { CloseTimeout = TimeSpan.FromMilliseconds(120) },
            SchedulingOptions = new SchedulingOptions { TickInterval = TimeSpan.FromMilliseconds(20) },
        };

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                Assert.Equal(100, await closeSignal.Task.WaitAsync(TimeSpan.FromSeconds(5)));
                var terminated = await killSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Same(process, terminated);
            }
            finally
            {
                await host.StopAsync();
            }
        }

        Assert.Equal([100], closer.Requests);
        Assert.Equal([process], terminator.Requests);
        var logFile = Assert.Single(Directory.GetFiles(paths.LogsDirectory, "timeguard-*.log"));
        var content = await File.ReadAllTextAsync(logFile);
        Assert.Contains("Мягкое закрытие приложения", content);
        Assert.Contains("Принудительное завершение после таймаута", content);
        Assert.Contains("Слежение запущено", content);
        Assert.Contains("Слежение остановлено", content);
        Assert.Contains("Найдены сессии ребёнка", content);
        Assert.Contains("включён резервный учёт", content);
        Assert.Contains("запуск запрещённого приложения", content);
    }

    [Fact]
    public async Task Host_StopFlushesPendingAccountedTime()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var child = new UserSessionInfo(1, @"TESTPC\Child", false, true, "S-1-5-21-1");
        var process = new RunningProcess(
            100,
            1,
            child.SessionId,
            @"C:\Games\game.exe",
            DateTimeOffset.UtcNow.AddMinutes(-5),
            null,
            @"TESTPC\Child");
        var snapshotCalls = 0;
        var secondTick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processes = new FakeProcessSnapshotProvider
        {
            Handler = _ =>
            {
                if (Interlocked.Increment(ref snapshotCalls) >= 2)
                {
                    secondTick.TrySetResult();
                }

                return [process];
            },
        };
        var options = new ServiceHostOptions
        {
            PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
            EnableAgentSupervisor = false,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
            UserSessionProvider = new FakeUserSessionProvider { Sessions = [child] },
            ProcessSnapshotProvider = processes,
            WindowCloser = new FakeWindowCloser(),
            ProcessTerminator = new FakeProcessTerminator(),
            SchedulingOptions = new SchedulingOptions
            {
                TickInterval = TimeSpan.FromMilliseconds(20),
                MaxConsumeInterval = TimeSpan.FromSeconds(2),
                StateSaveInterval = TimeSpan.FromHours(1),
            },
        };

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                await secondTick.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                await host.StopAsync();
            }
        }

        var saved = new StateStore(paths).LoadOrCreate().Value;
        saved.Validate();
        Assert.True(saved.SpentMs > 0);

        var logFile = Assert.Single(Directory.GetFiles(paths.LogsDirectory, "timeguard-*.log"));
        var content = await File.ReadAllTextAsync(logFile);
        Assert.Contains("Несохранённое состояние учёта сохранено в state.json при остановке службы.", content);
    }

    [Fact]
    public void CreateHost_RejectsInvalidAgentOptions()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));

        var pathException = Assert.Throws<ArgumentException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    AgentOptions = new AgentOptions { ExecutablePath = "TimeGuard.App.exe" },
                }));
        Assert.Equal(nameof(AgentOptions.ExecutablePath), pathException.ParamName);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    AgentOptions = new AgentOptions
                    {
                        ExecutablePath = @"C:\TimeGuard\TimeGuard.App.exe",
                        CheckInterval = TimeSpan.Zero,
                    },
                }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceHostFactory.CreateHost(
                [],
                paths,
                new ServiceHostOptions
                {
                    PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
                    AgentOptions = new AgentOptions
                    {
                        ExecutablePath = @"C:\TimeGuard\TimeGuard.App.exe",
                        RestartDelay = TimeSpan.FromHours(2),
                    },
                }));
    }

    [Fact]
    public async Task Host_StartsAgentSupervisor_WithOptionsAndFakeLauncher()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var child = new UserSessionInfo(1, @"TESTPC\Child", false, true, "S-1-5-21-1");
        var agentPath = @"C:\Program Files\TimeGuard\TimeGuard.App.exe";
        var launchSignal = new TaskCompletionSource<(int SessionId, string Path)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var launcher = new FakeAgentProcessLauncher
        {
            Handler = (sessionId, path) =>
            {
                launchSignal.TrySetResult((sessionId, path));
                return (true, 0);
            },
        };
        var options = new ServiceHostOptions
        {
            PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
            EnableAgentSupervisor = true,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
            AgentProcessLauncher = launcher,
            UserSessionProvider = new FakeUserSessionProvider { Sessions = [child] },
            ProcessSnapshotProvider = new FakeProcessSnapshotProvider(),
            AgentOptions = new AgentOptions
            {
                ExecutablePath = agentPath,
                CheckInterval = TimeSpan.FromMilliseconds(20),
                RestartDelay = TimeSpan.FromHours(1),
            },
        };

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                Assert.Equal((child.SessionId, agentPath),
                    await launchSignal.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            finally
            {
                await host.StopAsync();
            }
        }

        Assert.Equal([(child.SessionId, agentPath)], launcher.Requests);
        var logFile = Assert.Single(Directory.GetFiles(paths.LogsDirectory, "timeguard-*.log"));
        var content = await File.ReadAllTextAsync(logFile);
        Assert.Contains("Супервизор агента запущен", content);
        Assert.Contains(agentPath, content);
        Assert.Contains("Агент запущен в сессии 1", content);
        Assert.Contains("Супервизор агента остановлен", content);
    }

    [Fact]
    public async Task Host_AgentSupervisor_UsesRegisteredTelemetryStoreAndProcessTerminator()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var child = new UserSessionInfo(1, @"TESTPC\Child", false, true, "S-1-5-21-1");
        var agentPath = @"C:\Program Files\TimeGuard\TimeGuard.App.exe";
        var process = new RunningProcess(
            500,
            1,
            child.SessionId,
            agentPath,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            null,
            child.UserName);
        var terminated = new TaskCompletionSource<RunningProcess>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var terminator = new FakeProcessTerminator
        {
            Handler = candidate =>
            {
                terminated.TrySetResult(candidate);
                return new ProcessTerminationResult(ProcessTerminationOutcome.Terminated);
            },
        };
        var launcher = new FakeAgentProcessLauncher();
        var options = new ServiceHostOptions
        {
            PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
            EnableAgentSupervisor = true,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
            AgentProcessLauncher = launcher,
            UserSessionProvider = new FakeUserSessionProvider { Sessions = [child] },
            ProcessSnapshotProvider = new FakeProcessSnapshotProvider { Processes = [process] },
            WindowCloser = new FakeWindowCloser(),
            ProcessTerminator = terminator,
            AgentOptions = new AgentOptions
            {
                ExecutablePath = agentPath,
                CheckInterval = TimeSpan.FromMilliseconds(20),
                RestartDelay = TimeSpan.FromHours(1),
                HealthTimeout = TimeSpan.FromMilliseconds(60),
            },
        };

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                var actual = await terminated.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Same(process, actual);
                Assert.Equal(process.StartTime, actual.StartTime);
            }
            finally
            {
                await host.StopAsync();
            }
        }

        Assert.Empty(launcher.Requests);
        Assert.Contains(terminator.Requests, candidate => ReferenceEquals(candidate, process));
    }

    [Fact]
    public async Task Host_KeepsRunningAgentWhenLimitIsExhausted()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        var settings = TimeGuardSettings.CreateDefault();
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            settings.SetLimit(day, 0);
        }

        new SettingsStore(paths).Save(settings);

        var child = new UserSessionInfo(1, @"TESTPC\Child", false, true, "S-1-5-21-1");
        var agentPath = @"C:\TimeGuardTest\app\TimeGuard.App.exe";
        var agentProcess = new RunningProcess(
            100,
            1,
            child.SessionId,
            agentPath,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            null,
            child.UserName);
        var ticks = 0;
        var tickSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processes = new FakeProcessSnapshotProvider
        {
            Handler = _ =>
            {
                if (Interlocked.Increment(ref ticks) >= 3)
                {
                    tickSignal.TrySetResult();
                }

                return [agentProcess];
            },
        };
        var closer = new FakeWindowCloser();
        var terminator = new FakeProcessTerminator();
        var options = new ServiceHostOptions
        {
            PipeName = "TimeGuard.Test." + Guid.NewGuid().ToString("N"),
            EnableAgentSupervisor = false,
            UpdateReleaseClient = new FakeUpdateReleaseClient(),
            UserSessionProvider = new FakeUserSessionProvider { Sessions = [child] },
            ProcessSnapshotProvider = processes,
            WindowCloser = closer,
            ProcessTerminator = terminator,
            AgentOptions = new AgentOptions { ExecutablePath = agentPath },
            SchedulingOptions = new SchedulingOptions { TickInterval = TimeSpan.FromMilliseconds(20) },
        };

        using (var host = ServiceHostFactory.CreateHost([], paths, options))
        {
            await host.StartAsync();
            try
            {
                await tickSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                await host.StopAsync();
            }
        }

        Assert.True(ticks >= 3);
        Assert.Empty(closer.Requests);
        Assert.Empty(terminator.Requests);
        Assert.Equal(0L, new StateStore(paths).LoadOrCreate().Value.SpentMs);
    }

    [Fact]
    public async Task Host_StartWithCorruptedSettings_RecoversDefaultsAndWritesBackup()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.SettingsFilePath, "{ broken");

        using (var host = ServiceHostFactory.CreateHost(Array.Empty<string>(), paths, NewOptions()))
        {
            await host.StartAsync();
            await host.StopAsync();
        }

        var backup = Assert.Single(Directory.GetFiles(paths.DataDirectory, "settings.corrupt-*.json"));
        Assert.Equal("{ broken", File.ReadAllText(backup));
        Assert.True(File.Exists(paths.StateFilePath));

        var loaded = new SettingsStore(paths).LoadOrCreate();
        Assert.False(loaded.WasRecovered);
        Assert.Equal(TimeGuardSettings.DefaultResetHour, loaded.Value.ResetHour);
        Assert.NotEmpty(loaded.Value.AppRules);

        var logFile = Assert.Single(Directory.GetFiles(paths.LogsDirectory, "timeguard-*.log"));
        var content = await File.ReadAllTextAsync(logFile);
        Assert.Contains("не удалось загрузить или подготовить", content);
        Assert.Contains("восстановлены настройки по умолчанию", content);
        Assert.Contains("настройки восстановлены по умолчанию после ошибки", content);
        Assert.DoesNotContain("Не удалось инициализировать хранилище", content);
    }
}
