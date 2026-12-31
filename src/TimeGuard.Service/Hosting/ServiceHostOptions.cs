using TimeGuard.Ipc;
using TimeGuard.Service.Agents;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Scheduling;
using TimeGuard.Service.Security;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Hosting;

/// <summary>
/// Параметры сборки хоста службы. Значения по умолчанию используются в рабочей среде;
/// тесты могут задать уникальное имя канала, часы, провайдер идентичности клиента,
/// параметры PIN и телеметрии агента.
/// </summary>
public sealed class ServiceHostOptions
{
    public string PipeName { get; init; } = IpcProtocol.DefaultPipeName;

    public TimeProvider? TimeProvider { get; init; }

    public IClientIdentityProvider? ClientIdentityProvider { get; init; }

    public PinOptions? PinOptions { get; init; }

    public AgentTelemetryOptions? AgentTelemetryOptions { get; init; }

    public AgentOptions? AgentOptions { get; init; }

    public EnforcementOptions? EnforcementOptions { get; init; }

    public SchedulingOptions? SchedulingOptions { get; init; }

    public TelegramOptions? TelegramOptions { get; init; }

    public UpdateOptions? UpdateOptions { get; init; }

    /// <summary>Test override for the GitHub update release client; production uses GitHubUpdateClient.</summary>
    public IUpdateReleaseClient? UpdateReleaseClient { get; init; }

    /// <summary>Подмена Telegram Bot API клиента в тестах; по умолчанию реальный HTTP-клиент.</summary>
    public ITelegramBotClient? TelegramBotClient { get; init; }

    /// <summary>Запуск и сопровождение WPF-агента службой; отключается в тестах с подменами.</summary>
    public bool EnableAgentSupervisor { get; init; } = true;

    /// <summary>Подмена запуска агента в сессии пользователя для тестов на Linux.</summary>
    public IAgentProcessLauncher? AgentProcessLauncher { get; init; }

    /// <summary>Подмена мониторинга для интеграционных тестов; на Windows по умолчанию реальный провайдер.</summary>
    public IUserSessionProvider? UserSessionProvider { get; init; }

    public IProcessSnapshotProvider? ProcessSnapshotProvider { get; init; }

    public IWindowCloser? WindowCloser { get; init; }

    public IProcessTerminator? ProcessTerminator { get; init; }
}
