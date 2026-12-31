using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Хранилище последнего отчёта агента по каждой сессии. Время получения
/// проставляет служба; устаревшие отчёты (старше таймаута) не возвращаются.
/// </summary>
public interface IAgentTelemetryStore
{
    /// <summary>
    /// Сохраняет последний отчёт сессии, заменяя предыдущий. Пустой путь и хеш
    /// нормализуются в null; хеш без пути не хранится.
    /// </summary>
    AgentReport Record(
        int sessionId,
        string? foregroundPath,
        string? foregroundSha256,
        bool screenLocked,
        int? foregroundProcessId = null);

    /// <summary>
    /// Проверяет, есть ли у сессии свежий (в пределах таймаута) отчёт. Устаревшая
    /// запись сессии удаляется.
    /// </summary>
    bool HasFreshReport(int sessionId);

    /// <summary>
    /// Возвращает последние отчёты только по свежим (в пределах таймаута) сессиям,
    /// упорядоченные по ID сессии. Устаревшие записи удаляются.
    /// </summary>
    IReadOnlyList<AgentReport> GetFreshReports();
}
