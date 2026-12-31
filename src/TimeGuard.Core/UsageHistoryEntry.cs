namespace TimeGuard.Core;

/// <summary>Итог одного завершённого логического дня в истории учёта.</summary>
public sealed class UsageHistoryEntry
{
    public string LogicalDay { get; set; } = string.Empty;

    /// <summary>Действовавший в тот день лимит с учётом бонуса, миллисекунды.</summary>
    public long LimitMs { get; set; }

    public long SpentMs { get; set; }

    public Dictionary<string, long> SpentByAppMs { get; set; } = new(StringComparer.Ordinal);

    /// <summary>В этот логический день выдавался безлимит на сегодня.</summary>
    public bool BonusDay { get; set; }

    /// <summary>Сколько миллисекунд в этот день действовала пауза контроля.</summary>
    public long PausedMs { get; set; }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(LogicalDay))
        {
            throw new InvalidDataException("Запись истории без логического дня недопустима.");
        }

        try
        {
            _ = global::TimeGuard.Core.LogicalDay.ParseKey(LogicalDay);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException($"Некорректный ключ логического дня \"{LogicalDay}\" в истории.", ex);
        }

        if (LimitMs < 0)
        {
            throw new InvalidDataException("Лимит в записи истории не может быть отрицательным.");
        }

        if (SpentMs < 0)
        {
            throw new InvalidDataException("Расход в записи истории не может быть отрицательным.");
        }

        if (SpentByAppMs is null)
        {
            throw new InvalidDataException("Словарь расходов по приложениям в записи истории отсутствует.");
        }

        if (PausedMs < 0)
        {
            throw new InvalidDataException("Время паузы контроля в записи истории не может быть отрицательным.");
        }

        long sum = 0;
        foreach (var (path, spent) in SpentByAppMs)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidDataException("Запись истории содержит пустой путь приложения.");
            }

            if (spent < 0)
            {
                throw new InvalidDataException($"Отрицательный расход по приложению \"{path}\" в истории.");
            }

            if (spent > SpentMs - sum)
            {
                throw new InvalidDataException("Сумма расходов по приложениям в истории превышает общий расход дня.");
            }

            sum += spent;
        }
    }

    public UsageHistoryEntry Clone()
    {
        return new UsageHistoryEntry
        {
            LogicalDay = LogicalDay,
            LimitMs = LimitMs,
            SpentMs = SpentMs,
            SpentByAppMs = SpentByAppMs is null
                ? new Dictionary<string, long>(StringComparer.Ordinal)
                : new Dictionary<string, long>(SpentByAppMs, StringComparer.Ordinal),
            BonusDay = BonusDay,
            PausedMs = PausedMs,
        };
    }
}
