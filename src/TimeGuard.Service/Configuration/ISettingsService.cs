using TimeGuard.Core;

namespace TimeGuard.Service.Configuration;

/// <summary>
/// Слой применённых настроек службы: хранит актуальную копию, принимает изменения
/// (валидация → сохранение в settings.json → уведомление подписчиков) и отдаёт снимки.
/// </summary>
public interface ISettingsService
{
    /// <summary>Загружает исходные настройки в слой службы. Вызывается один раз при старте.</summary>
    void Initialize(TimeGuardSettings settings);

    /// <summary>
    /// Номер применённой версии настроек: увеличивается после каждой успешной
    /// инициализации или записи изменений. Позволяет кешировать производные данные
    /// и дешёво проверять, не устарели ли они.
    /// </summary>
    long Revision { get; }

    /// <summary>Возвращает независимую копию текущих настроек.</summary>
    TimeGuardSettings GetSnapshot();

    /// <summary>
    /// Возвращает копию порогов предупреждений без полного клонирования настроек.
    /// </summary>
    IReadOnlyList<int> GetWarningThresholds();

    /// <summary>
    /// Применяет изменение к копии текущих настроек, валидирует, сохраняет в хранилище,
    /// обновляет применённую копию и уведомляет подписчиков. При ошибке валидации или записи
    /// текущие настройки и файл не меняются.
    /// </summary>
    TimeGuardSettings Update(Action<TimeGuardSettings> mutate);
}
