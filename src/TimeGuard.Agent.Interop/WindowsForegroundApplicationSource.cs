using System.Runtime.Versioning;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// Читает приложение на переднем плане текущей сессии Windows и его SHA-256.
/// Если переднего окна нет, путь недоступен или файл нельзя прочитать, возвращает
/// null или приложение без хеша — запрос телеметрии всё равно будет отправлен.
/// Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsForegroundApplicationSource : IForegroundApplicationSource
{
    private readonly IWindowsForegroundApplicationApi _api;
    private readonly IExecutableHashProvider _hashProvider;

    public WindowsForegroundApplicationSource()
        : this(new WindowsForegroundApplicationApi(), new FileExecutableHashProvider())
    {
    }

    internal WindowsForegroundApplicationSource(
        IWindowsForegroundApplicationApi api,
        IExecutableHashProvider hashProvider)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _hashProvider = hashProvider ?? throw new ArgumentNullException(nameof(hashProvider));
    }

    public ForegroundApplication? GetForegroundApplication()
    {
        var processId = _api.GetForegroundProcessId();
        if (processId is null or <= 0)
        {
            return null;
        }

        var path = _api.TryGetProcessPath(processId.Value);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalizedPath = path.Trim();
        return new ForegroundApplication(
            normalizedPath,
            _hashProvider.TryComputeSha256(normalizedPath),
            processId.Value);
    }
}
