using TimeGuard.Service.Agents;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Scheduling;
using TimeGuard.Service.Security;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Hosting;

/// <summary>Проверенные и подставленные по умолчанию параметры сборки хоста.</summary>
internal sealed record ResolvedServiceHostOptions(
    TimeGuardPaths Paths,
    PinOptions PinOptions,
    AgentTelemetryOptions AgentTelemetryOptions,
    AgentOptions AgentOptions,
    EnforcementOptions EnforcementOptions,
    SchedulingOptions SchedulingOptions,
    TelegramOptions TelegramOptions,
    UpdateOptions UpdateOptions);

/// <summary>
/// Проверка <see cref="ServiceHostOptions"/> и подстановка значений по умолчанию
/// для путей, PIN, телеметрии, принуждения и расписания до регистрации модулей.
/// </summary>
internal static class ServiceHostOptionResolver
{
    public static ResolvedServiceHostOptions Resolve(
        TimeGuardPaths? paths,
        ServiceHostOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.PipeName))
        {
            throw new ArgumentException("Имя IPC-канала не может быть пустым.", nameof(options));
        }

        var resolvedPaths = paths ?? TimeGuardPaths.CreateDefault();
        var pinOptions = options.PinOptions ?? new PinOptions();
        pinOptions.Validate();
        var agentTelemetryOptions = options.AgentTelemetryOptions ?? new AgentTelemetryOptions();
        agentTelemetryOptions.Validate();
        var agentOptions = options.AgentOptions ?? new AgentOptions();
        agentOptions.Validate();
        var enforcementOptions = options.EnforcementOptions ?? new EnforcementOptions();
        enforcementOptions.Validate();
        var schedulingOptions = options.SchedulingOptions ?? new SchedulingOptions();
        schedulingOptions.Validate();
        var telegramOptions = options.TelegramOptions ?? new TelegramOptions();
        telegramOptions.Validate();
        var updateOptions = options.UpdateOptions ?? new UpdateOptions();
        updateOptions.Validate();

        return new ResolvedServiceHostOptions(
            resolvedPaths,
            pinOptions,
            agentTelemetryOptions,
            agentOptions,
            enforcementOptions,
            schedulingOptions,
            telegramOptions,
            updateOptions);
    }
}
