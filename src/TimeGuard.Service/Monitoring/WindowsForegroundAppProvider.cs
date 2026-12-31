using System.Runtime.Versioning;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Windows-реализация определения приложения на переднем плане для указанной сессии.
/// Читает переднее окно только для сессии текущего процесса: если запрошена другая
/// сессия, возвращает null. Нуждается в проверке на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsForegroundAppProvider : IForegroundAppProvider
{
    private readonly IWindowsForegroundApi _api;

    public WindowsForegroundAppProvider()
        : this(new WindowsForegroundApi())
    {
    }

    internal WindowsForegroundAppProvider(IWindowsForegroundApi api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public ForegroundAppInfo? GetForegroundApp(int sessionId)
    {
        if (sessionId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sessionId), sessionId, "Идентификатор сессии должен быть положительным.");
        }

        if (_api.CurrentSessionId != sessionId)
        {
            return null;
        }

        var processId = _api.GetForegroundProcessId();
        if (processId is null or <= 0)
        {
            return null;
        }

        var executablePath = _api.TryGetProcessPath(processId.Value);
        return new ForegroundAppInfo(sessionId, processId.Value, executablePath);
    }
}
