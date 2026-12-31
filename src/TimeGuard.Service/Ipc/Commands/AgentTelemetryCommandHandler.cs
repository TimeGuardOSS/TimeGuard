using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Принимает телеметрию агента (переднее приложение и блокировку экрана) без PIN.
/// Отчёт привязывается к интерактивной сессии отправителя из именованного канала;
/// сессия из запроса не принимается. Путь нормализуется по текущему SystemRoot,
/// SHA-256 приводится к нижнему регистру; хеш без пути отбрасывается.
/// </summary>
public sealed class AgentTelemetryCommandHandler : IIpcCommandHandler
{
    private readonly IAgentTelemetryStore _telemetryStore;
    private readonly ISettingsService _settingsService;
    private readonly ILogger<AgentTelemetryCommandHandler>? _logger;

    public AgentTelemetryCommandHandler(
        IAgentTelemetryStore telemetryStore,
        ISettingsService settingsService,
        ILogger<AgentTelemetryCommandHandler>? logger = null)
    {
        _telemetryStore = telemetryStore ?? throw new ArgumentNullException(nameof(telemetryStore));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _logger = logger;
    }

    public Type RequestType => typeof(AgentTelemetryRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);

        if (request is not AgentTelemetryRequest telemetry)
        {
            throw new ArgumentException(
                $"Ожидался запрос {nameof(AgentTelemetryRequest)}, получен {request.GetType().Name}.",
                nameof(request));
        }

        if (identity.SessionId is not { } sessionId || sessionId <= 0)
        {
            return IpcResponse.Error(
                IpcErrorCodes.AccessDenied,
                "Не удалось определить сессию отправителя телеметрии.");
        }

        string? path = null;
        if (!string.IsNullOrWhiteSpace(telemetry.ForegroundPath))
        {
            var systemRoot = _settingsService.GetSnapshot().SystemRoot;
            path = PathNormalizer.Normalize(telemetry.ForegroundPath, systemRoot);
        }

        string? hash = null;
        if (!string.IsNullOrWhiteSpace(telemetry.ForegroundSha256))
        {
            if (!Sha256Hash.TryNormalize(telemetry.ForegroundSha256, out hash))
            {
                throw new FormatException(
                    $"Некорректный SHA-256: должен состоять из {Sha256Hash.HexLength} шестнадцатеричных символов.");
            }
        }

        if (path is null)
        {
            hash = null;
        }

        var report = _telemetryStore.Record(
            sessionId,
            path,
            hash,
            telemetry.ScreenLocked,
            telemetry.ForegroundProcessId);
        _logger?.LogDebug(
            "Принята телеметрия сессии {SessionId}: передний план {ForegroundPath}, экран заблокирован: {ScreenLocked}.",
            report.SessionId,
            report.ForegroundPath,
            report.ScreenLocked);

        return IpcResponse.Accepted();
    }
}
