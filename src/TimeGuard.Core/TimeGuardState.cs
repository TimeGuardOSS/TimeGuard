namespace TimeGuard.Core;

/// <summary>
/// Сохраняемое состояние учёта. Ключ логического дня — строка yyyy-MM-dd;
/// время последнего наблюдения хранится как локальное настенное время без смещения зоны.
/// </summary>
public sealed class TimeGuardState
{
    public const int CurrentVersion = 2;

    /// <summary>Максимальный бонус за логический день — 24 часа.</summary>
    public const long MaxBonusMs = 24L * 60 * 60 * 1000;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Логический день, к которому относится накопленный расход. Пусто — состояние не инициализировано.</summary>
    public string LogicalDay { get; set; } = string.Empty;

    /// <summary>Израсходовано за логический день, миллисекунды.</summary>
    public long SpentMs { get; set; }

    /// <summary>
    /// Дополнительное время, выданное на текущий логический день (например, 15 минут),
    /// миллисекунды. Сбрасывается при смене логического дня.
    /// </summary>
    public long BonusMs { get; set; }

    /// <summary>Расход по нормализованным путям приложений, миллисекунды. Сумма не превышает SpentMs.</summary>
    public Dictionary<string, long> SpentByAppMs { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// История предыдущих завершённых логических дней (не более 7). Текущий день
    /// хранится в полях выше и в историю не дублируется.
    /// </summary>
    public List<UsageHistoryEntry> History { get; set; } = [];

    /// <summary>Максимальное наблюдённое локальное время (для обнаружения перевода часов назад).</summary>
    public DateTime LastObservedLocal { get; set; }

    /// <summary>Был ли в текущем логическом дне обнаружен перевод часов назад.</summary>
    public bool ClockRollbackDetected { get; set; }

    /// <summary>Активное временное послабление (безлимит на день или пауза контроля).</summary>
    public ControlOverrideKind ControlOverride { get; set; } = ControlOverrideKind.None;

    /// <summary>Локальное время выдачи активного послабления.</summary>
    public DateTime? ControlOverrideStartedLocal { get; set; }

    /// <summary>Локальное время окончания активного послабления.</summary>
    public DateTime? ControlOverrideExpiresLocal { get; set; }

    /// <summary>Был ли в текущем логическом дне выдан безлимит на сегодня.</summary>
    public bool BonusDayGranted { get; set; }

    /// <summary>Сколько миллисекунд текущий логический день действовала пауза контроля.</summary>
    public long PausedMs { get; set; }

    public void Validate()
    {
        if (Version != CurrentVersion)
        {
            throw new InvalidDataException(
                $"Неподдерживаемая версия состояния TimeGuard: {Version} (ожидается {CurrentVersion}).");
        }

        if (SpentMs < 0)
        {
            throw new InvalidDataException("Расход времени в состоянии не может быть отрицательным.");
        }

        if (BonusMs < 0)
        {
            throw new InvalidDataException("Дополнительное время в состоянии не может быть отрицательным.");
        }

        if (BonusMs > MaxBonusMs)
        {
            throw new InvalidDataException("Дополнительное время за логический день не может превышать 24 часа.");
        }

        if (PausedMs < 0)
        {
            throw new InvalidDataException("Время паузы контроля не может быть отрицательным.");
        }

        if (!Enum.IsDefined(ControlOverride))
        {
            throw new InvalidDataException($"Неизвестный вид послабления контроля: {(int)ControlOverride}.");
        }

        if (ControlOverride == ControlOverrideKind.None)
        {
            if (ControlOverrideStartedLocal is not null || ControlOverrideExpiresLocal is not null)
            {
                throw new InvalidDataException("Послабление контроля не указано, но сохранены его сроки.");
            }
        }
        else
        {
            if (ControlOverrideStartedLocal is not { } overrideStarted
                || ControlOverrideExpiresLocal is not { } overrideExpires)
            {
                throw new InvalidDataException("Для активного послабления контроля не указаны время начала и окончания.");
            }

            if (overrideExpires <= overrideStarted)
            {
                throw new InvalidDataException("Срок послабления контроля должен быть позже времени его выдачи.");
            }

            if (ControlOverride == ControlOverrideKind.BonusDay && !BonusDayGranted)
            {
                throw new InvalidDataException("Активный безлимит на сегодня не отмечен в состоянии дня.");
            }
        }

        if (SpentByAppMs is null)
        {
            throw new InvalidDataException("Словарь расходов по приложениям отсутствует.");
        }

        if (History is null)
        {
            throw new InvalidDataException("История логических дней отсутствует.");
        }

        if (History.Count > UsageHistory.RetentionDays)
        {
            throw new InvalidDataException(
                $"История не может содержать более {UsageHistory.RetentionDays} завершённых логических дней.");
        }

        DateOnly? currentDay = null;
        if (string.IsNullOrEmpty(LogicalDay))
        {
            if (SpentMs != 0 || SpentByAppMs.Count != 0 || BonusMs != 0)
            {
                throw new InvalidDataException(
                    "Состояние без логического дня не может содержать накопленный расход или дополнительное время.");
            }

            if (History.Count != 0)
            {
                throw new InvalidDataException("Состояние без логического дня не может содержать историю.");
            }
        }
        else
        {
            try
            {
                currentDay = global::TimeGuard.Core.LogicalDay.ParseKey(LogicalDay);
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException($"Некорректный ключ логического дня \"{LogicalDay}\".", ex);
            }
        }

        var historyDays = new HashSet<DateOnly>();
        foreach (var entry in History)
        {
            if (entry is null)
            {
                throw new InvalidDataException("История содержит пустую запись дня.");
            }

            entry.Validate();
            var entryDay = global::TimeGuard.Core.LogicalDay.ParseKey(entry.LogicalDay);
            if (!historyDays.Add(entryDay))
            {
                throw new InvalidDataException($"История содержит повторяющийся логический день \"{entry.LogicalDay}\".");
            }

            if (currentDay is { } today && entryDay >= today)
            {
                throw new InvalidDataException(
                    $"История содержит день \"{entry.LogicalDay}\", который не предшествует текущему дню \"{LogicalDay}\".");
            }
        }

        long sum = 0;
        foreach (var (path, spent) in SpentByAppMs)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidDataException("Расход по приложению содержит пустой путь.");
            }

            if (spent < 0)
            {
                throw new InvalidDataException($"Отрицательный расход по приложению \"{path}\".");
            }

            if (spent > SpentMs - sum)
            {
                throw new InvalidDataException("Сумма расходов по приложениям превышает общий расход.");
            }

            sum += spent;
        }
    }

    /// <summary>Глубокая копия состояния: изменения копии не затрагивают исходный объект.</summary>
    public TimeGuardState Clone()
    {
        return new TimeGuardState
        {
            Version = Version,
            LogicalDay = LogicalDay,
            SpentMs = SpentMs,
            BonusMs = BonusMs,
            SpentByAppMs = SpentByAppMs is null
                ? new Dictionary<string, long>(StringComparer.Ordinal)
                : new Dictionary<string, long>(SpentByAppMs, StringComparer.Ordinal),
            History = History is null
                ? []
                : History.Select(entry => entry is null ? null! : entry.Clone()).ToList(),
            LastObservedLocal = LastObservedLocal,
            ClockRollbackDetected = ClockRollbackDetected,
            ControlOverride = ControlOverride,
            ControlOverrideStartedLocal = ControlOverrideStartedLocal,
            ControlOverrideExpiresLocal = ControlOverrideExpiresLocal,
            BonusDayGranted = BonusDayGranted,
            PausedMs = PausedMs,
        };
    }
}
