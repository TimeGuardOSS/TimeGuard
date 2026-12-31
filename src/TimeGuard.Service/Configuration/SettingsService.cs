using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Configuration;

/// <summary>
/// Потокобезопасная реализация слоя применённых настроек. Изменения идут через копию:
/// сначала валидация, затем атомарное сохранение в <see cref="ISettingsStore"/>, замена
/// применённой копии и уведомление подписчиков. Логика учёта времени и принуждения сюда
/// не входит.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private readonly object _sync = new();
    private readonly ISettingsStore _store;
    private readonly ISettingsSubscriber[] _subscribers;
    private readonly ILogger<SettingsService> _logger;
    private TimeGuardSettings? _current;
    private long _revision;

    public SettingsService(
        ISettingsStore store,
        IEnumerable<ISettingsSubscriber> subscribers,
        ILogger<SettingsService> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(subscribers);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _subscribers = subscribers.ToArray();
        _logger = logger;
    }

    public void Initialize(TimeGuardSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();

        lock (_sync)
        {
            if (_current is not null)
            {
                throw new InvalidOperationException("Настройки службы уже инициализированы.");
            }

            _current = settings.Clone();
            _revision++;
        }
    }

    public long Revision
    {
        get
        {
            lock (_sync)
            {
                return _revision;
            }
        }
    }

    public TimeGuardSettings GetSnapshot()
    {
        lock (_sync)
        {
            return Current.Clone();
        }
    }

    public IReadOnlyList<int> GetWarningThresholds()
    {
        lock (_sync)
        {
            var thresholds = Current.WarningThresholdMinutes;
            return thresholds is null ? [] : [.. thresholds];
        }
    }

    public TimeGuardSettings Update(Action<TimeGuardSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        lock (_sync)
        {
            var candidate = Current.Clone();
            mutate(candidate);
            candidate.Validate();

            _store.Save(candidate);
            _current = candidate;
            _revision++;

            NotifySubscribers(candidate);
            _logger.LogInformation(
                "Настройки применены и сохранены: правил {RuleCount}, сброс в {ResetHour:00}:00.",
                candidate.AppRules.Count,
                candidate.ResetHour);

            return candidate.Clone();
        }
    }

    private TimeGuardSettings Current =>
        _current ?? throw new InvalidOperationException("Настройки службы ещё не инициализированы.");

    private void NotifySubscribers(TimeGuardSettings settings)
    {
        foreach (var subscriber in _subscribers)
        {
            try
            {
                subscriber.OnSettingsChanged(settings.Clone());
            }
            catch (Exception ex)
            {
                // Настройки уже сохранены и применены: сбой одного подписчика не должен
                // откатывать изменение или мешать остальным подписчикам.
                _logger.LogError(
                    ex,
                    "Подписчик {Subscriber} не обработал изменение настроек.",
                    subscriber.GetType().FullName);
            }
        }
    }
}
