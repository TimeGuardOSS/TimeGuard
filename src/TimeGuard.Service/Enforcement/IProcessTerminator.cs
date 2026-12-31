using TimeGuard.Core;

namespace TimeGuard.Service.Enforcement;

/// <summary>Принудительно завершает процесс после истечения таймаута мягкого закрытия.</summary>
public interface IProcessTerminator
{
    /// <summary>
    /// Завершает процесс, сверяя его с ожидаемым снимком (защита от повторного
    /// использования PID). Не блокирует вызывающий поток и не выбрасывает наружу
    /// ошибки доступа — они возвращаются в результате.
    /// </summary>
    ProcessTerminationResult Terminate(RunningProcess expectedProcess);
}
