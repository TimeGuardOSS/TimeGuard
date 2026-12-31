using TimeGuard.Core;

namespace TimeGuard.Service.Runtime;

/// <summary>
/// Текущее состояние учёта в памяти службы для команд управления: статус и выдача
/// дополнительного времени. Слежение и принуждение работают через <see cref="RuntimeState"/>,
/// а IPC-команды используют этот интерфейс.
/// </summary>
public interface IRuntimeState
{
    /// <summary>Час локального времени, в который сбрасывается дневной лимит (0–23).</summary>
    int ResetHour { get; }

    /// <summary>Копия применённых настроек службы для отчётов и подсказок.</summary>
    TimeGuardSettings GetSettingsSnapshot();

    /// <summary>Текущий статус с учётом локального времени службы.</summary>
    TimeGuardStatus GetStatus();

    /// <summary>
    /// Начисляет дополнительное время на текущий логический день, сохраняет состояние
    /// на диск и возвращает обновлённый статус.
    /// </summary>
    TimeGuardStatus GrantExtraTime(TimeSpan extra);

    /// <summary>
    /// Выдаёт безлимит на текущий логический день, сохраняет состояние и возвращает статус.
    /// Заменяет активную паузу контроля.
    /// </summary>
    TimeGuardStatus GrantBonusDay();

    /// <summary>
    /// Приостанавливает контроль на указанное время, сохраняет состояние и возвращает статус.
    /// Заменяет активный безлимит на сегодня.
    /// </summary>
    TimeGuardStatus GrantControlPause(TimeSpan duration);

    /// <summary>Досрочно снимает активное послабление контроля и сохраняет состояние.</summary>
    TimeGuardStatus CancelControlOverride();

    /// <summary>Учитывает время активной паузы контроля в счётчике текущего дня.</summary>
    TimeGuardStatus RecordPausedTime(DateTime localNow, TimeSpan elapsed);

    /// <summary>
    /// Статистика расхода за указанное число логических дней по возрастанию даты,
    /// заканчивающееся сегодняшним днём (от 1 до <see cref="UsageStatistics.MaxDays"/>).
    /// </summary>
    UsageStatistics GetUsageStatistics(int days = UsageStatistics.DefaultDays);
}
