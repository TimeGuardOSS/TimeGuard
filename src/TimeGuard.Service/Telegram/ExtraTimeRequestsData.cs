namespace TimeGuard.Service.Telegram;

/// <summary>
/// Содержимое extra-time-requests.json: активные и недавние заявки на дополнительное
/// время. Завершённые заявки хранятся ограниченное время, чтобы старые кнопки Telegram
/// не могли ничего изменить.
/// </summary>
public sealed class ExtraTimeRequestsData
{
    public const int CurrentVersion = 1;

    /// <summary>Сколько времени после истечения или решения хранится заявка.</summary>
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromHours(24);

    public int Version { get; set; } = CurrentVersion;

    public List<ExtraTimeRequestEntry> Requests { get; set; } = [];

    public ExtraTimeRequestsData Clone()
    {
        return new ExtraTimeRequestsData
        {
            Version = Version,
            Requests = Requests is null
                ? []
                : Requests.Select(entry => entry is null ? null! : entry.Clone()).ToList(),
        };
    }

    public void Validate()
    {
        if (Version != CurrentVersion)
        {
            throw new InvalidDataException(
                $"Неподдерживаемая версия хранилища заявок: {Version} (ожидается {CurrentVersion}).");
        }

        if (Requests is null)
        {
            throw new InvalidDataException("Список заявок на дополнительное время отсутствует.");
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Requests)
        {
            if (entry is null)
            {
                throw new InvalidDataException("Список заявок содержит пустую запись.");
            }

            entry.Validate();
            if (!ids.Add(entry.Request.Id))
            {
                throw new InvalidDataException(
                    $"Список заявок содержит повторяющийся идентификатор \"{entry.Request.Id}\".");
            }
        }
    }

    /// <summary>
    /// Удаляет заявки, срок хранения которых истёк. Для ожидающей заявки точкой отсчёта
    /// служит срок её истечения, для завершённой — время решения. Возвращает число удалённых.
    /// </summary>
    public int Prune(DateTimeOffset now, TimeSpan? retention = null)
    {
        var keepFor = retention ?? DefaultRetention;
        if (keepFor <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(retention),
                keepFor,
                "Срок хранения заявок должен быть положительным.");
        }

        if (Requests is null)
        {
            throw new InvalidDataException("Список заявок на дополнительное время отсутствует.");
        }

        return Requests.RemoveAll(entry =>
        {
            if (entry?.Request is null)
            {
                return true;
            }

            var reference = entry.Request.DecidedAtUtc ?? entry.Request.ExpiresAtUtc;
            return now >= reference + keepFor;
        });
    }
}
