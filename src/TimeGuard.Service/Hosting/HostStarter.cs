using System.Diagnostics;
using TimeGuard.Service.Paths;

namespace TimeGuard.Service.Hosting;

/// <summary>
/// Запуск полного хоста службы после того, как ранний диспетчер подключился
/// к SCM. Вынесен в отдельный тип, чтобы загрузка Generic Host и DI происходила
/// уже после перевода службы в START_PENDING с запросом дополнительного времени.
/// </summary>
internal static class HostStarter
{
    public static void Start(string[] args, ServiceHostBridge bridge) =>
        Start(args, bridge, paths: null);

    internal static void Start(string[] args, ServiceHostBridge bridge, TimeGuardPaths? paths)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(bridge);

        int exitCode = 1;
        try
        {
            var lifetime = new NativeServiceLifetime(bridge);
            exitCode = ServiceEntryPoint.Run(args, paths, lifetime);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"TimeGuardSvc: не удалось запустить хост службы: {ex}");
            bridge.MarkFailed();
            exitCode = 1;
        }
        finally
        {
            bridge.MarkHostExited(exitCode);
        }
    }
}
