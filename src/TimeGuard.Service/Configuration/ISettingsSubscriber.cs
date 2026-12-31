using TimeGuard.Core;

namespace TimeGuard.Service.Configuration;

/// <summary>
/// Подписчик на изменения применённых настроек. Получает независимую копию,
/// которую можно читать, но не следует изменять.
/// </summary>
public interface ISettingsSubscriber
{
    void OnSettingsChanged(TimeGuardSettings settings);
}
