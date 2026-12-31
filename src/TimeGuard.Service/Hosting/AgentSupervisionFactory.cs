using TimeGuard.Service.Agents;

namespace TimeGuard.Service.Hosting;

/// <summary>
/// Выбор реализации запуска агента в сессии пользователя и решение о запуске
/// супервизора: на Windows используется реальный launcher, в тестах на других
/// платформах — явная подмена из <see cref="ServiceHostOptions"/>.
/// </summary>
internal static class AgentSupervisionFactory
{
    public static bool ShouldStartSupervisor(ServiceHostOptions options) =>
        options.EnableAgentSupervisor
        && (options.AgentProcessLauncher is not null || OperatingSystem.IsWindows());

    public static IAgentProcessLauncher ResolveLauncher(ServiceHostOptions options)
    {
        if (options.AgentProcessLauncher is not null)
        {
            return options.AgentProcessLauncher;
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsAgentProcessLauncher();
        }

        throw new PlatformNotSupportedException(
            "Запуск агента в сессии пользователя Windows недоступен на этой платформе.");
    }
}
