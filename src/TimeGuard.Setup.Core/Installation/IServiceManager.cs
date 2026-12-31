using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Параметры регистрации службы TimeGuardSvc в SCM.</summary>
public sealed record ServiceRegistration(string DisplayName, string Description, string BinaryPath);

/// <summary>Управление службой TimeGuard (SCM/sc.exe, изолировано в Interop).</summary>
public interface IServiceManager
{
    bool Exists();

    Task RegisterAsync(
        ServiceRegistration registration,
        ISetupLog log,
        CancellationToken cancellationToken = default);

    Task StartAsync(TimeSpan timeout, ISetupLog log, CancellationToken cancellationToken = default);

    Task StopAsync(TimeSpan timeout, ISetupLog log, CancellationToken cancellationToken = default);

    Task DeleteAsync(TimeSpan timeout, ISetupLog log, CancellationToken cancellationToken = default);
}
