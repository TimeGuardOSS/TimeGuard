using TimeGuard.Core;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Изолированный доступ к завершению процессов Windows для тестирования
/// <see cref="WindowsProcessTerminator"/> без Windows API.
/// </summary>
internal interface IWindowsProcessTerminationApi
{
    ProcessTerminationResult Terminate(RunningProcess expectedProcess);
}
