using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Память службы о недавно наблюдавшихся приложениях: пути процессов из сессий
/// ребёнка и приложения на переднем плане из свежих отчётов агента. Нужна окну
/// настроек для списка недавних/наблюдаемых приложений.
/// </summary>
public interface IObservedApplicationStore
{
    /// <summary>
    /// Обновляет наблюдения по снимку мониторинга: приложения из снимка помечаются
    /// запущенными, остальные — нет; устаревшие записи вне срока хранения отбрасываются.
    /// При передаче резолвера для запущенных процессов запоминается источник наследования,
    /// если все экземпляры одного пути наследуют от одного родителя.
    /// </summary>
    void Observe(
        MonitoringSnapshot snapshot,
        string systemRoot,
        DateTimeOffset observedAt,
        ProcessStatusResolver? resolver = null);

    /// <summary>Текущие наблюдения, отсортированные по времени последнего наблюдения.</summary>
    IReadOnlyList<ObservedApplication> GetSnapshot();
}
