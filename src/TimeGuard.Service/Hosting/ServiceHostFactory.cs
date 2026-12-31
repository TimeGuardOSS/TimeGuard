using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TimeGuard.Service.Agents;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Ipc.Commands;
using TimeGuard.Service.Logging;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Runtime;
using TimeGuard.Service.Scheduling;
using TimeGuard.Service.Security;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Hosting;

/// <summary>
/// Сборка DI-контейнера и хоста службы TimeGuardSvc. Здесь только выбор модулей
/// и их регистрация: проверка опций вынесена в <see cref="ServiceHostOptionResolver"/>,
/// выбор платформенных реализаций — в <see cref="MonitoringComponentFactory"/>.
/// </summary>
public static class ServiceHostFactory
{
    public static IHost CreateHost(string[] args, TimeGuardPaths? paths = null) =>
        CreateHost(args, paths, new ServiceHostOptions());

    public static IHost CreateHost(string[] args, TimeGuardPaths? paths, ServiceHostOptions options) =>
        CreateHost(args, paths, options, hostLifetime: null);

    public static IHost CreateHost(
        string[] args,
        TimeGuardPaths? paths,
        ServiceHostOptions options,
        IHostLifetime? hostLifetime)
    {
        ArgumentNullException.ThrowIfNull(args);
        var resolved = ServiceHostOptionResolver.Resolve(paths, options);

        // Каталог содержимого фиксируем по папке исполняемого файла, чтобы служба
        // не зависела от рабочего каталога System32.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        // Под SCM используется ранний диспетчер WindowsServiceBootstrap: он подключается
        // к SCM до загрузки Generic Host и передаёт сюда NativeServiceLifetime. В
        // интерактивном запуске и тестах остаётся стандартный жизненный цикл хоста.
        if (hostLifetime is not null)
        {
            builder.Services.AddSingleton<IHostLifetime>(hostLifetime);
        }

        AddStorageServices(builder.Services, resolved, options);
        AddRuntimeAndSecurityServices(builder.Services, resolved);
        AddUpdateServices(builder.Services, options, resolved);
        AddTelegramServices(builder.Services, options, resolved);
        AddMonitoringAndEnforcementServices(builder.Services, options, resolved);
        AddIpcServices(builder.Services, options);
        AddSchedulingServices(builder.Services, resolved);
        AddAgentSupervisionServices(builder.Services, options, resolved);

        builder.Logging.AddTimeGuardFileLogger(resolved.Paths.LogsDirectory);
        builder.Services.AddHostedService<ServiceRuntime>();
        builder.Services.AddHostedService<UpdateCheckWorker>();
        builder.Services.AddHostedService<TelegramBotWorker>();
        builder.Services.AddHostedService<ExtraTimeRequestWorker>();
        builder.Services.AddHostedService<TelegramNotificationWorker>();
        builder.Services.AddHostedService<NamedPipeIpcServer>();
        if (OperatingSystem.IsWindows() || MonitoringComponentFactory.HasFullOverrides(options))
        {
            builder.Services.AddHostedService<UsageTickWorker>();
        }

        if (AgentSupervisionFactory.ShouldStartSupervisor(options))
        {
            builder.Services.AddHostedService<AgentSupervisor>();
        }

        return builder.Build();
    }

    private static void AddStorageServices(
        IServiceCollection services,
        ResolvedServiceHostOptions resolved,
        ServiceHostOptions options)
    {
        services.AddSingleton(resolved.Paths);
        services.AddSingleton(options);
        services.AddSingleton(options.TimeProvider ?? TimeProvider.System);
        services.AddSingleton<IStorageAccessControl, StorageAccessControl>();
        services.AddSingleton<ISettingsStore>(
            provider => new SettingsStore(provider.GetRequiredService<TimeGuardPaths>()));
        services.AddSingleton<IStateStore>(
            provider => new StateStore(provider.GetRequiredService<TimeGuardPaths>()));
        services.AddSingleton<IPinStore>(
            provider => new PinStore(provider.GetRequiredService<TimeGuardPaths>()));
        services.AddSingleton<ITelegramSettingsStore>(
            provider => new TelegramSettingsStore(provider.GetRequiredService<TimeGuardPaths>()));
        services.AddSingleton<IExtraTimeRequestsStore>(
            provider => new ExtraTimeRequestsStore(provider.GetRequiredService<TimeGuardPaths>()));
        services.AddSingleton<ITelegramNotificationStateStore>(
            provider => new TelegramNotificationStateStore(provider.GetRequiredService<TimeGuardPaths>()));
        services.AddSingleton<IUpdateStateStore>(
            provider => new UpdateStateStore(provider.GetRequiredService<TimeGuardPaths>()));
        services.AddSingleton(resolved.PinOptions);
        services.AddSingleton<StorageBootstrapper>();
    }

    private static void AddUpdateServices(
        IServiceCollection services,
        ServiceHostOptions options,
        ResolvedServiceHostOptions resolved)
    {
        services.AddSingleton(resolved.UpdateOptions);
        services.AddKeyedSingleton<HttpClient>("updates", (_, _) => new HttpClient(
            new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        });
        services.AddSingleton<IUpdateReleaseClient>(provider => options.UpdateReleaseClient
            ?? new GitHubUpdateClient(
                provider.GetRequiredKeyedService<HttpClient>("updates"),
                resolved.UpdateOptions,
                provider.GetRequiredService<ILogger<GitHubUpdateClient>>()));
        services.AddSingleton(provider => new UpdateCheckService(
            provider.GetRequiredService<IUpdateReleaseClient>(),
            provider.GetRequiredService<ISettingsService>(),
            provider.GetRequiredService<IUpdateStateStore>(),
            provider.GetRequiredService<UpdateOptions>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<UpdateCheckService>>()));
        services.AddSingleton<IUpdateCheckService>(
            provider => provider.GetRequiredService<UpdateCheckService>());
    }

    private static void AddTelegramServices(
        IServiceCollection services,
        ServiceHostOptions options,
        ResolvedServiceHostOptions resolved)
    {
        services.AddSingleton(resolved.TelegramOptions);
        services.AddSingleton(new HttpClient { Timeout = Timeout.InfiniteTimeSpan });
        services.AddSingleton<ITelegramBotClient>(provider => options.TelegramBotClient
            ?? new TelegramBotClient(
                provider.GetRequiredService<HttpClient>(),
                requestTimeout: resolved.TelegramOptions.RequestTimeout));
        services.AddSingleton<ExtraTimeRequestRegistry>();
        services.AddSingleton(provider => new TelegramBotService(
            provider.GetRequiredService<ITelegramSettingsStore>(),
            provider.GetRequiredService<ExtraTimeRequestRegistry>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<TelegramBotService>>()));
        services.AddSingleton<ITelegramBotService>(
            provider => provider.GetRequiredService<TelegramBotService>());
        services.AddSingleton<IExtraTimeRequestService>(provider => new ExtraTimeRequestService(
            provider.GetRequiredService<TelegramBotService>(),
            provider.GetRequiredService<ExtraTimeRequestRegistry>(),
            provider.GetRequiredService<IRuntimeState>(),
            provider.GetRequiredService<ITelegramBotClient>(),
            provider.GetRequiredService<TelegramOptions>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<ExtraTimeRequestService>>()));
        services.AddSingleton<TelegramBotCommandService>(provider => new TelegramBotCommandService(
            provider.GetRequiredService<TelegramBotService>(),
            provider.GetRequiredService<IRuntimeState>(),
            provider.GetRequiredService<ExtraTimeRequestRegistry>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IObservedApplicationStore>()));
        services.AddSingleton<TelegramNotificationService>();
        services.AddSingleton<TelegramTestMessageService>();
    }

    private static void AddRuntimeAndSecurityServices(
        IServiceCollection services,
        ResolvedServiceHostOptions resolved)
    {
        services.AddSingleton<IPinService, PinService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<RuntimeState>();
        services.AddSingleton<IRuntimeState>(
            provider => provider.GetRequiredService<RuntimeState>());
        services.AddSingleton<ISettingsSubscriber>(
            provider => provider.GetRequiredService<RuntimeState>());
        services.AddSingleton(resolved.AgentTelemetryOptions);
        services.AddSingleton<IAgentTelemetryStore, AgentTelemetryStore>();
        services.AddSingleton<IObservedApplicationStore, ObservedApplicationStore>();
    }

    private static void AddMonitoringAndEnforcementServices(
        IServiceCollection services,
        ServiceHostOptions options,
        ResolvedServiceHostOptions resolved)
    {
        services.AddSingleton(resolved.EnforcementOptions);
        services.AddSingleton<IUserSessionProvider>(
            _ => MonitoringComponentFactory.ResolveUserSessionProvider(options));
        services.AddSingleton<IProcessSnapshotProvider>(
            _ => MonitoringComponentFactory.ResolveProcessSnapshotProvider(options));
        services.AddSingleton<IProcessPathProvider>(
            provider => MonitoringComponentFactory.ResolveProcessPathProvider(
                provider.GetRequiredService<IProcessSnapshotProvider>()));
        services.AddSingleton<IWindowCloser>(
            provider => MonitoringComponentFactory.ResolveWindowCloser(provider, options));
        services.AddSingleton<IProcessTerminator>(
            provider => MonitoringComponentFactory.ResolveProcessTerminator(provider, options));
        services.AddSingleton(new ProtectedProcessPolicy(
            Environment.ProcessId,
            [resolved.AgentOptions.ExecutablePath]));
        services.AddSingleton<MonitoringSnapshotCollector>();
        services.AddSingleton<EnforcementCoordinator>();
        services.AddSingleton<IForbiddenLaunchSource>(
            provider => provider.GetRequiredService<EnforcementCoordinator>());
        services.AddSingleton<UsageTickProcessor>();
    }

    private static void AddIpcServices(IServiceCollection services, ServiceHostOptions options)
    {
        services.AddSingleton<IIpcStatusProvider, IpcStatusProvider>();
        services.AddSingleton<IIpcApplicationsProvider, IpcApplicationsProvider>();
        services.AddSingleton<IIpcCommandHandler, StatusCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, StatusSummaryCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, SetLimitCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, SetResetHourCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, AddRuleCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, RemoveRuleCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, GrantExtraTimeCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, GrantBonusDayCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, GrantControlPauseCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, CancelControlOverrideCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, SetPinCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, AgentTelemetryCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, VerifyPinCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, StatisticsCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, ApplicationsCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, SetWarningThresholdsCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, TelegramSettingsCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, SetTelegramTokenCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, RemoveTelegramTokenCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, CreateTelegramPairingCodeCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, UnlinkTelegramChatCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, SetTelegramNotificationSettingsCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, SendTelegramTestMessageCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, RequestExtraTimeApprovalCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, ExtraTimeApprovalStatusCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, CancelExtraTimeApprovalCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, UpdateStatusCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, CheckForUpdatesCommandHandler>();
        services.AddSingleton<IIpcCommandHandler, SetUpdateAutoCheckCommandHandler>();
        services.AddSingleton<IpcCommandRouter>();
        services.AddSingleton(new IpcServerOptions { PipeName = options.PipeName });
        services.AddSingleton<IClientIdentityProvider>(
            _ => options.ClientIdentityProvider
                 ?? (OperatingSystem.IsWindows()
                     ? new WindowsClientIdentityProvider()
                     : new UnsupportedClientIdentityProvider()));
    }

    private static void AddSchedulingServices(
        IServiceCollection services,
        ResolvedServiceHostOptions resolved)
    {
        services.AddSingleton(resolved.SchedulingOptions);
    }

    private static void AddAgentSupervisionServices(
        IServiceCollection services,
        ServiceHostOptions options,
        ResolvedServiceHostOptions resolved)
    {
        services.AddSingleton(resolved.AgentOptions);
        services.AddSingleton<IAgentProcessLauncher>(
            _ => AgentSupervisionFactory.ResolveLauncher(options));
    }
}
