using System.Collections.ObjectModel;
using System.Globalization;
using TimeGuard.Agent;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Formatting;
using TimeGuard.App.Core.Services;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Секция статистики: сводка за сегодня, карточки логических дней (по умолчанию 7)
/// и расход по приложениям выбранного дня из IPC-команды `statistics`.
/// </summary>
public sealed class StatisticsViewModel : ObservableObject
{
    private sealed record AppUsageEntry(string Path, long SpentMs, object? Icon);

    private sealed record DayUsage(long SpentMs, List<AppUsageEntry> Applications);

    private readonly IAgentServiceClient _client;
    private readonly IApplicationIconProvider _iconProvider;
    private readonly Dictionary<string, DayUsage> _usageByDay = new(StringComparer.OrdinalIgnoreCase);
    private StatisticsDayViewModel? _today;
    private StatisticsDayViewModel? _selectedDay;
    private string _statusMessage = string.Empty;
    private StatusMessageKind _statusKind = StatusMessageKind.None;
    private string _systemRoot = TimeGuardSettings.DefaultSystemRoot;
    private bool _showSystemApplications;
    private int _hiddenSystemApplicationsCount;

    public StatisticsViewModel(
        IAgentServiceClient client,
        IApplicationIconProvider iconProvider)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _iconProvider = iconProvider ?? throw new ArgumentNullException(nameof(iconProvider));
        Days = [];
        TodayApplications = [];
        RefreshCommand = new AsyncRelayCommand(
            () => LoadAsync(),
            onError: ex => SetStatus(ex.Message, StatusMessageKind.Error));
    }

    public StatisticsDayViewModel? Today
    {
        get => _today;
        private set => SetProperty(ref _today, value);
    }

    public ObservableCollection<StatisticsDayViewModel> Days { get; }

    /// <summary>Выбранный в карточках день; по умолчанию сегодняшний.</summary>
    public StatisticsDayViewModel? SelectedDay
    {
        get => _selectedDay;
        set
        {
            if (SetProperty(ref _selectedDay, value))
            {
                OnPropertyChanged(nameof(ApplicationsTitle));
                RebuildVisibleApplications();
            }
        }
    }

    /// <summary>Расход по приложениям за выбранный день (по умолчанию сегодня).</summary>
    public ObservableCollection<AppUsageItemViewModel> TodayApplications { get; }

    /// <summary>Заголовок списка приложений с днём выбранной карточки.</summary>
    public string ApplicationsTitle => SelectedDay is null
        ? "Расход по приложениям"
        : $"Расход по приложениям — {SelectedDay.CardTitle}";

    /// <summary>Показывать ли системные приложения в разбивке по расходу.</summary>
    public bool ShowSystemApplications
    {
        get => _showSystemApplications;
        set
        {
            if (SetProperty(ref _showSystemApplications, value))
            {
                RebuildVisibleApplications();
            }
        }
    }

    public int HiddenSystemApplicationsCount
    {
        get => _hiddenSystemApplicationsCount;
        private set
        {
            if (SetProperty(ref _hiddenSystemApplicationsCount, value))
            {
                OnPropertyChanged(nameof(HiddenSystemApplicationsText));
                OnPropertyChanged(nameof(HasHiddenSystemApplications));
                OnPropertyChanged(nameof(EmptyApplicationsText));
            }
        }
    }

    public string HiddenSystemApplicationsText =>
        $"Скрыто системных приложений: {HiddenSystemApplicationsCount}";

    public bool HasHiddenSystemApplications => HiddenSystemApplicationsCount > 0;

    public bool HasVisibleApplications => TodayApplications.Count > 0;

    public bool IsApplicationsEmpty => TodayApplications.Count == 0;

    public string EmptyApplicationsText
    {
        get
        {
            if (!IsApplicationsEmpty)
            {
                return string.Empty;
            }

            var isToday = SelectedDay?.IsToday ?? true;
            if (HasHiddenSystemApplications)
            {
                return isToday
                    ? "Все приложения с расходом за сегодня скрыты как системные."
                    : "Все приложения с расходом за выбранный день скрыты как системные.";
            }

            return isToday
                ? "Сегодня ещё нет расхода по приложениям."
                : "За выбранный день нет данных о расходе по приложениям.";
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public StatusMessageKind StatusKind
    {
        get => _statusKind;
        private set
        {
            if (SetProperty(ref _statusKind, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => StatusKind != StatusMessageKind.None;

    public AsyncRelayCommand RefreshCommand { get; }

    /// <summary>Задаёт системный корень для фильтра системных приложений.</summary>
    public void SetSystemRoot(string? systemRoot)
    {
        _systemRoot = string.IsNullOrWhiteSpace(systemRoot)
            ? TimeGuardSettings.DefaultSystemRoot
            : systemRoot;
        RebuildVisibleApplications();
    }

    public async Task<bool> LoadAsync(
        int days = UsageStatistics.DefaultDays,
        CancellationToken cancellationToken = default)
    {
        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.GetStatisticsAsync(days, cancellationToken))
            .ConfigureAwait(true);
        if (!response.Success || response.Statistics is null)
        {
            SetStatus(
                response.Success
                    ? "Служба не вернула статистику."
                    : AgentCommandRunner.GetErrorMessage(response),
                StatusMessageKind.Error);
            return false;
        }

        Initialize(response.Statistics);
        return true;
    }

    public void Initialize(IpcStatisticsSnapshot statistics)
    {
        ArgumentNullException.ThrowIfNull(statistics);
        var todaySnapshot = statistics.Today;
        if (todaySnapshot is null)
        {
            Today = null;
            Days.Clear();
            _usageByDay.Clear();
            _selectedDay = null;
            OnPropertyChanged(nameof(SelectedDay));
            OnPropertyChanged(nameof(ApplicationsTitle));
            SetProperty(ref _showSystemApplications, false, nameof(ShowSystemApplications));
            RebuildVisibleApplications();
            SetStatus("Служба вернула неполную статистику.", StatusMessageKind.Warning);
            return;
        }

        Today = new StatisticsDayViewModel(todaySnapshot);
        Days.Clear();
        _usageByDay.Clear();
        // Сначала свежие дни: сегодняшняя карточка видна сразу и выбрана по умолчанию.
        foreach (var day in (statistics.Days ?? []).AsEnumerable().Reverse())
        {
            if (day is null)
            {
                continue;
            }

            Days.Add(new StatisticsDayViewModel(day));
            _usageByDay[day.LogicalDay] = BuildDayUsage(day);
        }

        if (Days.Count == 0)
        {
            Days.Add(Today);
        }

        // Снимок Today — источник истины для сегодняшнего дня.
        _usageByDay[todaySnapshot.LogicalDay] = BuildDayUsage(todaySnapshot);

        // Состояние фильтра между открытиями окна не сохраняется.
        SetProperty(ref _showSystemApplications, false, nameof(ShowSystemApplications));

        _selectedDay = Days.FirstOrDefault(day => day.IsToday)
            ?? Days.FirstOrDefault(day => string.Equals(
                day.LogicalDay,
                todaySnapshot.LogicalDay,
                StringComparison.OrdinalIgnoreCase))
            ?? Today;
        OnPropertyChanged(nameof(SelectedDay));
        OnPropertyChanged(nameof(ApplicationsTitle));
        RebuildVisibleApplications();
        SetStatus(string.Empty, StatusMessageKind.None);
    }

    private void SetStatus(string message, StatusMessageKind kind)
    {
        StatusMessage = message;
        StatusKind = string.IsNullOrWhiteSpace(message) ? StatusMessageKind.None : kind;
    }

    private DayUsage BuildDayUsage(IpcDayUsageSnapshot day)
    {
        var spentMs = Math.Max(0, day.SpentMs);
        var applications = new List<AppUsageEntry>();
        if (spentMs > 0)
        {
            var apps = day.SpentByAppMs ?? [];
            foreach (var (path, appSpentMs) in apps)
            {
                if (string.IsNullOrWhiteSpace(path) || appSpentMs <= 0)
                {
                    continue;
                }

                applications.Add(new AppUsageEntry(
                    path,
                    appSpentMs,
                    _iconProvider.GetIcon(path)));
            }
        }

        return new DayUsage(spentMs, applications);
    }

    private void RebuildVisibleApplications()
    {
        TodayApplications.Clear();
        var hiddenCount = 0;
        if (SelectedDay is not null
            && _usageByDay.TryGetValue(SelectedDay.LogicalDay, out var usage))
        {
            foreach (var entry in usage.Applications
                         .OrderByDescending(item => item.SpentMs)
                         .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase))
            {
                var isSystemApplication = SystemApplicationPolicy.IsSystemApplication(
                    entry.Path,
                    _systemRoot);
                if (isSystemApplication && !ShowSystemApplications)
                {
                    hiddenCount++;
                    continue;
                }

                TodayApplications.Add(new AppUsageItemViewModel(
                    entry.Path,
                    entry.SpentMs,
                    usage.SpentMs,
                    entry.Icon,
                    isSystemApplication));
            }
        }

        HiddenSystemApplicationsCount = hiddenCount;
        OnPropertyChanged(nameof(HasVisibleApplications));
        OnPropertyChanged(nameof(IsApplicationsEmpty));
        OnPropertyChanged(nameof(EmptyApplicationsText));
    }
}
