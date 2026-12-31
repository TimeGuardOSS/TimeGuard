using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent;

/// <summary>
/// Собирает телеметрию агента для очередной отправки: переднее приложение,
/// нормализованный SHA-256 и признак блокировки экрана. Не зависит от WPF и Windows API.
/// </summary>
public sealed class AgentTelemetryCollector
{
    private readonly IForegroundApplicationSource _foregroundApplications;
    private readonly IScreenLockSource _screenLock;

    public AgentTelemetryCollector(
        IForegroundApplicationSource foregroundApplications,
        IScreenLockSource screenLock)
    {
        _foregroundApplications = foregroundApplications
                                  ?? throw new ArgumentNullException(nameof(foregroundApplications));
        _screenLock = screenLock ?? throw new ArgumentNullException(nameof(screenLock));
    }

    /// <summary>
    /// Формирует запрос телеметрии. При отсутствии переднего приложения путь и хеш
    /// передаются как null, но запрос всё равно отправляется вместе с признаком блокировки.
    /// </summary>
    public AgentTelemetryRequest Capture()
    {
        var app = _foregroundApplications.GetForegroundApplication();
        var path = string.IsNullOrWhiteSpace(app?.ExecutablePath)
            ? null
            : app!.ExecutablePath.Trim();

        string? hash = null;
        if (path is not null && Sha256Hash.TryNormalize(app?.Sha256, out var normalizedHash))
        {
            hash = normalizedHash;
        }

        int? processId = path is not null && app?.ProcessId is > 0
            ? app.ProcessId
            : null;

        return new AgentTelemetryRequest
        {
            ForegroundPath = path,
            ForegroundSha256 = hash,
            ForegroundProcessId = processId,
            ScreenLocked = _screenLock.IsScreenLocked(),
        };
    }
}
