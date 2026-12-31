using TimeGuard.Agent;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Formatting;
using TimeGuard.App.Core.Services;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Состояние агента для трея и главного окна: остаток времени, лимит, доступность
/// службы, предупреждения и переход в состояние «время вышло». Команды с PIN из
/// главного окна идут через <see cref="PinGate"/>, а окно «Время вышло» передаёт
/// введённый PIN напрямую; бизнес-правила остаются на службе.
/// </summary>
public sealed class AgentStatusViewModel : ObservableObject
{
    private readonly IAgentServiceClient _client;
    private readonly AgentStatusActions _actions;
    private readonly IUserNotificationService _notifications;
    private readonly IAppNavigation _navigation;
    private readonly ISettingsAccessService _settingsAccess;
    private readonly AgentSessionInfo _session;

    private bool _hasStatus;
    private bool _isServiceAvailable;
    private string _connectionStatusText = "Подключение к службе…";
    private string _logicalDay = string.Empty;
    private TimeSpan _limit;
    private TimeSpan _spent;
    private TimeSpan _remaining;
    private TimeSpan _bonus;
    private bool _isExhausted;
    private bool _telegramApprovalAvailable;
    private bool _exhaustedSurfaced;
    private ControlOverrideKind _controlOverride;
    private DateTime? _controlOverrideExpiresLocal;

    public AgentStatusViewModel(
        AgentSessionInfo session,
        IAgentServiceClient client,
        IPinPromptService pinPrompt,
        IUserNotificationService notifications,
        IAppNavigation navigation,
        ISettingsAccessService settingsAccess)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        ArgumentNullException.ThrowIfNull(pinPrompt);
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _settingsAccess = settingsAccess ?? throw new ArgumentNullException(nameof(settingsAccess));
        _actions = new AgentStatusActions(
            client,
            new PinGate(client, pinPrompt),
            _notifications,
            _session.IsAdministrator,
            ApplyFullStatus);

        GrantExtraTimeCommand = new AsyncRelayCommand(
            () => GrantExtraTimeAsync(),
            onError: ex => _notifications.ShowError("Добавить время", ex.Message));
        OpenExtraTimeDialogCommand = new AsyncRelayCommand(
            () => _navigation.ShowExtraTimeDialogAsync(),
            onError: ex => _notifications.ShowError("Добавить время", ex.Message));
        RefreshStatusCommand = new AsyncRelayCommand(
            RefreshStatusAsync,
            onError: ex => SetServiceUnavailable(ex.Message));
        OpenSettingsCommand = new AsyncRelayCommand(
            () => _settingsAccess.OpenSettingsAsync(SettingsTab.Limits),
            onError: ex => _notifications.ShowError("Настройки", ex.Message));
        OpenStatisticsCommand = new AsyncRelayCommand(
            () => _settingsAccess.OpenSettingsAsync(SettingsTab.Statistics),
            onError: ex => _notifications.ShowError("Статистика", ex.Message));
        VerifyPinCommand = new AsyncRelayCommand(
            () => VerifyPinAsync(),
            onError: ex => _notifications.ShowError("Ввод PIN", ex.Message));
        ShowMainWindowCommand = new RelayCommand(_navigation.ShowMainWindow);
        HideCommand = new RelayCommand(_navigation.HideMainWindow);
        ExitCommand = new RelayCommand(_navigation.ShutdownApp);
    }

    public event Action<UsageWarning>? WarningRaised;

    public event Action? ExhaustedRaised;

    public AgentSessionInfo Session => _session;

    public bool IsAdministrator => _session.IsAdministrator;

    public string SessionTitle => AgentStatusPresenter.FormatSessionTitle(_session);

    public string RoleText => AgentStatusPresenter.FormatRoleText(IsAdministrator);

    public bool HasStatus => _hasStatus;

    public bool IsServiceAvailable => _isServiceAvailable;

    public string ConnectionStatusText => _connectionStatusText;

    public bool IsExhausted => _isExhausted;

    /// <summary>
    /// Можно ли запросить дополнительное время через Telegram: токен задан,
    /// бот готов, родительский чат привязан. Приходит только в облегчённом снимке.
    /// </summary>
    public bool TelegramApprovalAvailable => _telegramApprovalAvailable;

    public TimeSpan Remaining => _remaining;

    public TimeSpan Limit => _limit;

    public TimeSpan Spent => _spent;

    public string RemainingText =>
        AgentStatusPresenter.FormatRemainingText(_hasStatus, _remaining);

    public string LimitText => AgentStatusPresenter.FormatLimitText(_hasStatus, _limit);

    public string SpentText => AgentStatusPresenter.FormatSpentText(_hasStatus, _spent);

    public string BonusText => AgentStatusPresenter.FormatBonusText(_hasStatus, _bonus);

    /// <summary>Бонус для карточки «Обзора»: например, «+15 мин» или «0 мин».</summary>
    public string BonusDisplayText =>
        AgentStatusPresenter.FormatBonusDisplayText(_hasStatus, _bonus);

    public string LogicalDayText =>
        AgentStatusPresenter.FormatLogicalDayText(_hasStatus, _logicalDay);

    public ControlOverrideKind ControlOverride => _controlOverride;

    public bool HasControlOverride => _controlOverride != ControlOverrideKind.None;

    public bool IsBonusDay => _controlOverride == ControlOverrideKind.BonusDay;

    public bool IsControlPaused => _controlOverride == ControlOverrideKind.Pause;

    public string ControlOverrideText
    {
        get
        {
            if (!_hasStatus || _controlOverride == ControlOverrideKind.None)
            {
                return string.Empty;
            }

            var until = _controlOverrideExpiresLocal is { } expires
                ? $" до {expires:HH:mm}"
                : string.Empty;
            return _controlOverride == ControlOverrideKind.BonusDay
                ? $"Безлимит на сегодня{until}"
                : $"Пауза контроля{until}";
        }
    }

    public string StatusSummary =>
        AgentStatusPresenter.FormatStatusSummary(
            _hasStatus,
            _isExhausted,
            RemainingText,
            _controlOverride,
            _controlOverrideExpiresLocal);

    public double RemainingPercent =>
        AgentStatusPresenter.CalculateRemainingPercent(_hasStatus, _limit, _remaining);

    public AsyncRelayCommand GrantExtraTimeCommand { get; }

    /// <summary>Открывает диалог выбора времени и PIN из раздела «Обзор».</summary>
    public AsyncRelayCommand OpenExtraTimeDialogCommand { get; }

    public AsyncRelayCommand RefreshStatusCommand { get; }

    public AsyncRelayCommand OpenSettingsCommand { get; }

    public AsyncRelayCommand OpenStatisticsCommand { get; }

    public AsyncRelayCommand VerifyPinCommand { get; }

    public RelayCommand ShowMainWindowCommand { get; }

    public RelayCommand HideCommand { get; }

    public RelayCommand ExitCommand { get; }

    /// <summary>Применяет результат одного шага <see cref="AgentLoop"/>.</summary>
    public void ApplyTick(AgentTickResult tick)
    {
        ArgumentNullException.ThrowIfNull(tick);
        var poll = tick.Status;
        if (!poll.Attempted)
        {
            return;
        }

        if (poll.Succeeded && poll.Status is not null)
        {
            ApplyStatusInternal(poll.Status, poll.Warnings);
            return;
        }

        var message = poll.Error?.Message
                      ?? (poll.Response is { Success: false }
                          ? AgentCommandRunner.GetErrorMessage(poll.Response)
                          : "Служба не вернула снимок статуса.");
        SetServiceUnavailable(message);
    }

    /// <summary>Применяет облегчённый снимок статуса, полученный от службы.</summary>
    public void ApplyStatus(IpcStatusSummarySnapshot status)
    {
        ArgumentNullException.ThrowIfNull(status);
        ApplyStatusInternal(status, warnings: null);
    }

    public async Task RefreshStatusAsync()
    {
        var response = await AgentCommandRunner.ExecuteAsync(() => _client.GetStatusSummaryAsync())
            .ConfigureAwait(true);
        if (response.Success && response.StatusSummary is not null)
        {
            ApplyStatusInternal(response.StatusSummary, warnings: null);
        }
        else
        {
            SetServiceUnavailable(AgentCommandRunner.GetErrorMessage(response));
        }
    }

    /// <summary>
    /// Добавляет дополнительные минуты. В сессии ребёнка запрашивает PIN и повторяет
    /// запрос при `pin-invalid`; администратору PIN не нужен.
    /// </summary>
    public Task<OperationResult> GrantExtraTimeAsync(
        int minutes = GrantExtraTimeRequest.DefaultMinutes,
        CancellationToken cancellationToken = default) =>
        _actions.GrantExtraTimeAsync(minutes, cancellationToken);

    /// <summary>
    /// Добавляет минуты с PIN, введённым во встроенном поле окна (без модального
    /// диалога). Ошибки возвращаются вызывающему для показа рядом с полем; в сессии
    /// администратора PIN не нужен.
    /// </summary>
    public Task<OperationResult> GrantExtraTimeWithPinAsync(
        string? pin,
        int minutes = GrantExtraTimeRequest.DefaultMinutes,
        CancellationToken cancellationToken = default) =>
        _actions.GrantExtraTimeWithPinAsync(pin, minutes, cancellationToken);

    /// <summary>
    /// Создаёт заявку на удалённое одобрение родителем в Telegram. PIN не нужен:
    /// заявка сама время не начисляет; служба проверяет доступность бота и лимиты.
    /// </summary>
    public Task<ExtraTimeApprovalResult> RequestExtraTimeApprovalAsync(
        int minutes = ExtraTimeRequestRules.DefaultMinutes,
        CancellationToken cancellationToken = default) =>
        _actions.RequestExtraTimeApprovalAsync(minutes, cancellationToken);

    /// <summary>Запрашивает актуальный статус заявки на удалённое одобрение.</summary>
    public Task<ExtraTimeApprovalResult> GetExtraTimeApprovalStatusAsync(
        string requestId,
        CancellationToken cancellationToken = default) =>
        _actions.GetExtraTimeApprovalStatusAsync(requestId, cancellationToken);

    /// <summary>Отменяет ожидающую заявку на удалённое одобрение.</summary>
    public Task<ExtraTimeApprovalResult> CancelExtraTimeApprovalAsync(
        string requestId,
        CancellationToken cancellationToken = default) =>
        _actions.CancelExtraTimeApprovalAsync(requestId, cancellationToken);

    /// <summary>
    /// Проверяет PIN через службу (ручная проверка PIN без настроек). В сессии
    /// администратора ввод PIN не требуется; в сессии ребёнка неверные попытки
    /// учитывает служба.
    /// </summary>
    public Task<OperationResult> VerifyPinAsync(CancellationToken cancellationToken = default) =>
        _actions.VerifyPinAsync(cancellationToken);

    private void ApplyFullStatus(IpcStatusSnapshot status)
    {
        var accounting = status.Accounting;
        if (accounting is null || string.IsNullOrWhiteSpace(accounting.LogicalDay))
        {
            SetServiceUnavailable("Служба вернула некорректный снимок статуса.");
            return;
        }

        ApplyAccounting(
            accounting.LogicalDay,
            accounting.LimitMs,
            accounting.SpentMs,
            accounting.RemainingMs,
            accounting.BonusMs,
            accounting.IsExhausted,
            _telegramApprovalAvailable,
            warnings: null,
            accounting.ControlOverride,
            accounting.ControlOverrideExpiresLocal);
    }

    private void ApplyStatusInternal(
        IpcStatusSummarySnapshot status,
        IReadOnlyList<UsageWarning>? warnings)
    {
        var accounting = status.Accounting;
        if (accounting is null || string.IsNullOrWhiteSpace(accounting.LogicalDay))
        {
            SetServiceUnavailable("Служба вернула некорректный снимок статуса.");
            return;
        }

        ApplyAccounting(
            accounting.LogicalDay,
            accounting.LimitMs,
            accounting.SpentMs,
            accounting.RemainingMs,
            accounting.BonusMs,
            accounting.IsExhausted,
            status.TelegramApprovalAvailable,
            warnings,
            accounting.ControlOverride,
            accounting.ControlOverrideExpiresLocal);
    }

    private void ApplyAccounting(
        string logicalDay,
        long limitMs,
        long spentMs,
        long remainingMs,
        long bonusMs,
        bool isExhausted,
        bool telegramApprovalAvailable,
        IReadOnlyList<UsageWarning>? warnings,
        ControlOverrideKind controlOverride = ControlOverrideKind.None,
        DateTime? controlOverrideExpiresLocal = null)
    {
        _hasStatus = true;
        _isServiceAvailable = true;
        _connectionStatusText = "Служба доступна";
        _logicalDay = logicalDay;
        _limit = TimeSpan.FromMilliseconds(Math.Max(0, limitMs));
        _spent = TimeSpan.FromMilliseconds(Math.Max(0, spentMs));
        _remaining = TimeSpan.FromMilliseconds(Math.Max(0, remainingMs));
        _bonus = TimeSpan.FromMilliseconds(Math.Max(0, bonusMs));
        _isExhausted = isExhausted;
        _telegramApprovalAvailable = telegramApprovalAvailable;
        _controlOverride = controlOverride;
        _controlOverrideExpiresLocal = controlOverrideExpiresLocal;

        RaiseStatusProperties();

        if (_isExhausted)
        {
            if (!_exhaustedSurfaced)
            {
                _exhaustedSurfaced = true;
                ExhaustedRaised?.Invoke();
            }
        }
        else
        {
            _exhaustedSurfaced = false;
        }

        if (warnings is not null)
        {
            foreach (var warning in warnings)
            {
                WarningRaised?.Invoke(warning);
            }
        }
    }

    private void SetServiceUnavailable(string? message)
    {
        _isServiceAvailable = false;
        _connectionStatusText = string.IsNullOrWhiteSpace(message)
            ? "Служба недоступна"
            : $"Служба недоступна: {message}";
        OnPropertyChanged(nameof(IsServiceAvailable));
        OnPropertyChanged(nameof(ConnectionStatusText));
    }

    private void RaiseStatusProperties()
    {
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(IsServiceAvailable));
        OnPropertyChanged(nameof(ConnectionStatusText));
        OnPropertyChanged(nameof(IsExhausted));
        OnPropertyChanged(nameof(TelegramApprovalAvailable));
        OnPropertyChanged(nameof(ControlOverride));
        OnPropertyChanged(nameof(HasControlOverride));
        OnPropertyChanged(nameof(IsBonusDay));
        OnPropertyChanged(nameof(IsControlPaused));
        OnPropertyChanged(nameof(ControlOverrideText));
        OnPropertyChanged(nameof(Remaining));
        OnPropertyChanged(nameof(Limit));
        OnPropertyChanged(nameof(Spent));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(LimitText));
        OnPropertyChanged(nameof(SpentText));
        OnPropertyChanged(nameof(BonusText));
        OnPropertyChanged(nameof(BonusDisplayText));
        OnPropertyChanged(nameof(LogicalDayText));
        OnPropertyChanged(nameof(StatusSummary));
        OnPropertyChanged(nameof(RemainingPercent));
    }
}
