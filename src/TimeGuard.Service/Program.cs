using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Hosting;

namespace TimeGuard.Service;

/// <summary>
/// Точка входа TimeGuardSvc: режим одноразового помощника закрытия окон в сессии
/// пользователя или запуск композиции модулей службы.
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            if (WindowCloseHelper.TryRun(args, out var helperExitCode))
            {
                return helperExitCode;
            }
        }

        // Под SCM подключаемся к диспетчеру служб до загрузки Generic Host и
        // остальных зависимостей: на холодной загрузке Windows их JIT и чтение
        // с диска могут занять десятки секунд, а SCM ждёт подключения службы.
        if (args.Length == 0 && OperatingSystem.IsWindows())
        {
            var serviceExitCode = WindowsServiceBootstrap.TryRunAsService(args);
            if (serviceExitCode is not null)
            {
                return serviceExitCode.Value;
            }
        }

        return ServiceEntryPoint.Run(args);
    }
}
