using System.Globalization;
using TimeGuard.Agent;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Services;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Секция «Telegram»: сохранение/удаление токена бота, статус проверки и long polling,
/// тестовое сообщение, одноразовый код привязки родительского чата, отвязка чата,
/// настройки уведомлений, список команд и права одобрения. Сохранённый токен
/// в интерфейс не возвращается; пока раздел открыт, снимок службы периодически
/// обновляется, а незаконченные правки уведомлений не затираются опросом.
/// </summary>
public sealed class SettingsTelegramViewModel : ObservableObject, IDisposable
{
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    private readonly IAgentServiceClient _client;
    private readonly IClipboardService _clipboard;
    private readonly IExternalLinkService _linkService;
    private readonly TimeProvider _timeProvider;
    private readonly TelegramSettingsPoller _poller;
    private string? _pin;
    private string _token = string.Empty;
    private bool _isTokenConfigured;
    private TelegramBotStatus _status = TelegramBotStatus.NotConfigured;
    private string? _botUsername;
    private string? _lastError;
    private TelegramPollingState _pollingState = TelegramPollingState.Stopped;
    private DateTimeOffset? _lastPollingSuccessAtUtc;
    private string? _lastPollingError;
    private DateTimeOffset? _lastPollingErrorAtUtc;
    private IReadOnlyList<IpcTelegramBotCommand> _availableCommands = [];
    private bool _isChatLinked;
    private string? _linkedChatTitle;
    private IReadOnlyList<TelegramChatItemViewModel> _linkedChats = [];
    private TelegramChatRole _pairingCodeRole = TelegramChatRole.Parent;
    private string _pairingCode = string.Empty;
    private DateTimeOffset? _pairingCodeExpiresAtUtc;
    private bool _notifyThresholds = true;
    private string _notificationThresholdsText = "10, 5, 1";
    private bool _notifyLimitExhausted = true;
    private bool _notifyDailySummary = true;
    private string _dailySummaryTimeText = "21:00";
    private bool _notifyForbiddenLaunch;
    private bool _notificationSettingsDirty;
    private string _statusMessage = string.Empty;
    private StatusMessageKind _statusKind = StatusMessageKind.None;
    private bool _isBusy;
    private bool _isActive = true;
    private bool _disposed;
    private int _operationVersion;

    public SettingsTelegramViewModel(
        IAgentServiceClient client,
        IClipboardService clipboard,
        TimeProvider? timeProvider = null,
        IExternalLinkService? linkService = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _linkService = linkService ?? new UnavailableExternalLinkService();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _poller = new TelegramSettingsPoller(
            RefreshInterval,
            _timeProvider,
            () => ShouldPoll,
            PurgeExpiredPairingCode,
            cancellationToken => RefreshAsync(cancellationToken));

        SaveTokenCommand = new AsyncRelayCommand(
            async () => await SaveTokenAsync().ConfigureAwait(true),
            () => !IsBusy,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        RemoveTokenCommand = new AsyncRelayCommand(
            async () => await RemoveTokenAsync().ConfigureAwait(true),
            () => !IsBusy && IsTokenConfigured,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        CreatePairingCodeCommand = new AsyncRelayCommand(
            async () => await CreatePairingCodeAsync(TelegramChatRole.Parent).ConfigureAwait(true),
            () => !IsBusy && CanCreatePairingCode,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        CreateObserverPairingCodeCommand = new AsyncRelayCommand(
            async () => await CreatePairingCodeAsync(TelegramChatRole.Observer).ConfigureAwait(true),
            () => !IsBusy && CanCreatePairingCode,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        CopyPairingCodeCommand = new RelayCommand(
            () => CopyPairingCode(),
            () => !IsBusy && HasPairingCode);
        OpenPairingLinkCommand = new RelayCommand(
            () => OpenPairingLink(),
            () => !IsBusy && HasPairingDeepLink);
        UnlinkChatCommand = new AsyncRelayCommand(
            async () => await UnlinkChatAsync().ConfigureAwait(true),
            () => !IsBusy && IsChatLinked,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        UnlinkChatLinkCommand = new ParameterizedRelayCommand(
            parameter =>
            {
                if (parameter is string linkId && linkId.Length > 0)
                {
                    _ = UnlinkChatAsync(linkId);
                }
            },
            parameter => !IsBusy && parameter is string linkId && linkId.Length > 0);
        SaveNotificationSettingsCommand = new AsyncRelayCommand(
            async () => await SaveNotificationSettingsAsync().ConfigureAwait(true),
            () => !IsBusy,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        SendTestMessageCommand = new AsyncRelayCommand(
            async () => await SendTestMessageAsync().ConfigureAwait(true),
            () => !IsBusy && CanSendTestMessage,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
    }

    /// <summary>Введённый пользователем токен; после сохранения и удаления очищается.</summary>
    public string Token
    {
        get => _token;
        set => SetProperty(ref _token, value ?? string.Empty);
    }

    public bool IsTokenConfigured => _isTokenConfigured;

    public TelegramBotStatus Status => _status;

    public bool IsCheckingToken =>
        _isTokenConfigured && _status == TelegramBotStatus.Checking;

    public bool IsReady =>
        _isTokenConfigured && _status == TelegramBotStatus.Ready;

    public bool HasPollingError => _pollingState == TelegramPollingState.Error;

    public bool HasTokenError =>
        _status == TelegramBotStatus.Error && !HasPollingError;

    public string BotUsernameText => TelegramSettingsPresenter.FormatBotUsername(_botUsername);

    public bool HasBotUsername => BotUsernameText.Length > 0;

    public string TokenStatusTitle =>
        TelegramSettingsPresenter.FormatBotStatusTitle(_status, _pollingState);

    public string TokenStatusDescription =>
        TelegramSettingsPresenter.FormatBotStatusDescription(_status, _pollingState);

    public string TokenErrorText =>
        TelegramSettingsPresenter.FormatTokenErrorText(HasTokenError, _lastError);

    public TelegramPollingState PollingState => _pollingState;

    public bool IsPollingActive => _pollingState == TelegramPollingState.Active;

    public string PollingStatusTitle =>
        TelegramSettingsPresenter.FormatPollingStatusTitle(_pollingState, _isTokenConfigured);

    public string PollingStatusDescription =>
        TelegramSettingsPresenter.FormatPollingStatusDescription(_pollingState, _isTokenConfigured);

    public string LastPollingSuccessText =>
        TelegramSettingsPresenter.FormatLastPollingSuccessText(
            _lastPollingSuccessAtUtc,
            _timeProvider.GetUtcNow(),
            _timeProvider.LocalTimeZone);

    public string LastPollingErrorText =>
        TelegramSettingsPresenter.FormatLastPollingErrorText(
            _lastPollingError,
            _lastPollingErrorAtUtc,
            _timeProvider.GetUtcNow(),
            _timeProvider.LocalTimeZone);

    public bool HasLastPollingError => !string.IsNullOrWhiteSpace(_lastPollingError);

    public IReadOnlyList<IpcTelegramBotCommand> AvailableCommands => _availableCommands;

    public bool HasAvailableCommands => _availableCommands.Count > 0;

    public string ApproverText =>
        TelegramSettingsPresenter.FormatApproverText(
            _isTokenConfigured,
            _status,
            _isChatLinked,
            _linkedChatTitle);

    public bool CanSendTestMessage =>
        _isTokenConfigured
        && _status == TelegramBotStatus.Ready
        && _isChatLinked;

    public string TestMessageHintText => CanSendTestMessage
        ? "Сообщение придёт во все привязанные чаты; доставку подтвердит ответ Telegram."
        : "Кнопка станет доступна после успешной проверки токена и привязки хотя бы одного чата.";

    public bool IsChatLinked => _isChatLinked;

    public bool IsChatUnlinked => !_isChatLinked;

    public string LinkedChatText =>
        TelegramSettingsPresenter.FormatLinkedChatText(_isChatLinked, _linkedChatTitle);

    public IReadOnlyList<TelegramChatItemViewModel> LinkedChats => _linkedChats;

    public bool HasLinkedChats => _linkedChats.Count > 0;

    public bool HasParentChat => _linkedChats.Any(chat => chat.Role == TelegramChatRole.Parent);

    public bool HasMultipleChats => _linkedChats.Count > 1;

    public string PairingCodeRoleText => _pairingCodeRole == TelegramChatRole.Observer
        ? "Новый чат наблюдателя: уведомления без права одобрения."
        : "Новый родительский чат: заявки и управление контролем.";

    public string PairingCode => _pairingCode;

    public bool HasPairingCode => _pairingCode.Length > 0;

    public DateTimeOffset? PairingCodeExpiresAtUtc => _pairingCodeExpiresAtUtc;

    public string PairingCommandText =>
        HasPairingCode ? $"/start {_pairingCode}" : string.Empty;

    /// <summary>
    /// Deep link для открытия бота с кодом привязки; используется как содержимое QR-кода
    /// и для перехода из интерфейса. Пустая строка, пока нет кода или имени бота.
    /// </summary>
    public string PairingDeepLink =>
        TelegramSettingsPresenter.BuildPairingDeepLink(
            HasPairingCode,
            _botUsername,
            _pairingCode);

    /// <summary>Короткая ссылка для отображения: <c>t.me/&lt;bot&gt;?start=&lt;код&gt;</c>.</summary>
    public string PairingLinkText =>
        TelegramSettingsPresenter.BuildPairingLinkText(PairingDeepLink);

    public bool HasPairingDeepLink => PairingDeepLink.Length > 0;

    public string PairingCodeExpiryText =>
        TelegramSettingsPresenter.BuildPairingCodeExpiryText(
            HasPairingCode,
            _pairingCodeExpiresAtUtc,
            _timeProvider.GetUtcNow(),
            _timeProvider.LocalTimeZone);

    public string PairingHintText =>
        TelegramSettingsPresenter.BuildPairingHintText(
            _isChatLinked,
            _isTokenConfigured,
            _status,
            HasPairingCode,
            HasBotUsername,
            BotUsernameText,
            PairingCommandText,
            PairingLinkText,
            HasPairingDeepLink);

    public bool CanCreatePairingCode =>
        _isTokenConfigured
        && _status == TelegramBotStatus.Ready
        && _linkedChats.Count < MaxLinkedChats;

    public bool CanAddMoreChats => CanCreatePairingCode;

    public bool IsChatLimitReached => _linkedChats.Count >= MaxLinkedChats;

    public string LinkedChatsSummaryText => _linkedChats.Count switch
    {
        0 => "Ни один чат ещё не привязан.",
        1 => "Привязан 1 чат.",
        _ => $"Привязано чатов: {_linkedChats.Count} из {MaxLinkedChats}.",
    };

    private const int MaxLinkedChats = 4;

    public bool NotifyThresholds
    {
        get => _notifyThresholds;
        set
        {
            if (SetProperty(ref _notifyThresholds, value))
            {
                MarkNotificationSettingsDirty();
            }
        }
    }

    public string NotificationThresholdsText
    {
        get => _notificationThresholdsText;
        set
        {
            if (SetProperty(ref _notificationThresholdsText, value ?? string.Empty))
            {
                MarkNotificationSettingsDirty();
            }
        }
    }

    public bool NotifyLimitExhausted
    {
        get => _notifyLimitExhausted;
        set
        {
            if (SetProperty(ref _notifyLimitExhausted, value))
            {
                MarkNotificationSettingsDirty();
            }
        }
    }

    public bool NotifyDailySummary
    {
        get => _notifyDailySummary;
        set
        {
            if (SetProperty(ref _notifyDailySummary, value))
            {
                MarkNotificationSettingsDirty();
            }
        }
    }

    public string DailySummaryTimeText
    {
        get => _dailySummaryTimeText;
        set
        {
            if (SetProperty(ref _dailySummaryTimeText, value ?? string.Empty))
            {
                MarkNotificationSettingsDirty();
            }
        }
    }

    public bool NotifyForbiddenLaunch
    {
        get => _notifyForbiddenLaunch;
        set
        {
            if (SetProperty(ref _notifyForbiddenLaunch, value))
            {
                MarkNotificationSettingsDirty();
            }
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

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                UpdateCommandStates();
            }
        }
    }

    public AsyncRelayCommand SaveTokenCommand { get; }

    public AsyncRelayCommand RemoveTokenCommand { get; }

    public AsyncRelayCommand CreatePairingCodeCommand { get; }

    public AsyncRelayCommand CreateObserverPairingCodeCommand { get; }

    public ParameterizedRelayCommand UnlinkChatLinkCommand { get; }

    public RelayCommand CopyPairingCodeCommand { get; }

    /// <summary>Открывает deep link привязки в системном обработчике (Telegram/браузер).</summary>
    public RelayCommand OpenPairingLinkCommand { get; }

    public AsyncRelayCommand UnlinkChatCommand { get; }

    public AsyncRelayCommand SaveNotificationSettingsCommand { get; }

    public AsyncRelayCommand SendTestMessageCommand { get; }

    /// <summary>
    /// Применяет начальный снимок службы и запоминает подтверждённый PIN ребёнка.
    /// Если снимок не загружен, в секции показывается переданная ошибка.
    /// </summary>
    public void Initialize(
        IpcTelegramSettingsSnapshot? snapshot,
        string? pin = null,
        string? loadError = null)
    {
        _pin = pin;
        StopPolling();
        _operationVersion++;
        Token = string.Empty;

        if (snapshot is null)
        {
            ApplySnapshot(new IpcTelegramSettingsSnapshot(), applyNotificationSettings: true);
            SetStatus(
                string.IsNullOrWhiteSpace(loadError)
                    ? "Настройки Telegram не загружены."
                    : loadError,
                StatusMessageKind.Error);
        }
        else
        {
            ApplySnapshot(snapshot, applyNotificationSettings: true);
            SetStatus(string.Empty, StatusMessageKind.None);
        }

        UpdatePolling();
    }

    /// <summary>
    /// Включает или выключает периодическое обновление снимка. При уходе с раздела
    /// опрос останавливается, при возвращении — возобновляется, если он ещё нужен.
    /// </summary>
    public void SetActive(bool isActive)
    {
        if (_disposed || _isActive == isActive)
        {
            return;
        }

        _isActive = isActive;
        if (!_isActive)
        {
            StopPolling();
            return;
        }

        PurgeExpiredPairingCode();
        UpdatePolling();
    }

    /// <summary>Однократно обновляет снимок Telegram из службы.</summary>
    public async Task<bool> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return false;
        }

        var version = _operationVersion;
        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.GetTelegramSettingsAsync(_pin, cancellationToken))
            .ConfigureAwait(true);
        if (_disposed
            || cancellationToken.IsCancellationRequested
            || version != _operationVersion)
        {
            return false;
        }

        if (!response.Success || response.TelegramSettings is null)
        {
            return false;
        }

        ApplySnapshot(response.TelegramSettings);
        UpdatePolling();
        return true;
    }

    public async Task<bool> SaveTokenAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        var token = Token.Trim();
        if (token.Length == 0)
        {
            SetStatus("Введите токен Telegram-бота.", StatusMessageKind.Warning);
            return false;
        }

        if (!TelegramTokenRules.IsValid(token))
        {
            SetStatus(
                "Токен Telegram-бота имеет неверный формат. Ожидается строка вида «123456789:буквы_и_цифры».",
                StatusMessageKind.Warning);
            return false;
        }

        BeginOperation();
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.SetTelegramTokenAsync(token, _pin, cancellationToken))
                .ConfigureAwait(true);
            if (!response.Success || response.TelegramSettings is null)
            {
                var message = response.Success
                    ? "Служба не вернула состояние Telegram."
                    : AgentCommandRunner.GetErrorMessage(response);
                SetStatus(RedactToken(message, token), StatusMessageKind.Error);
                return false;
            }

            ApplySnapshot(response.TelegramSettings);
            Token = string.Empty;
            SetStatus("Токен сохранён.", StatusMessageKind.Success);
            return true;
        }
        finally
        {
            EndOperation();
        }
    }

    public async Task<bool> RemoveTokenAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        if (!IsTokenConfigured)
        {
            SetStatus("Токен ещё не задан.", StatusMessageKind.Info);
            return false;
        }

        BeginOperation();
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.RemoveTelegramTokenAsync(_pin, cancellationToken))
                .ConfigureAwait(true);
            if (!response.Success || response.TelegramSettings is null)
            {
                SetStatus(
                    response.Success
                        ? "Служба не вернула состояние Telegram."
                        : AgentCommandRunner.GetErrorMessage(response),
                    StatusMessageKind.Error);
                return false;
            }

            ApplySnapshot(response.TelegramSettings);
            Token = string.Empty;
            SetStatus("Токен удалён, привязка чата сброшена.", StatusMessageKind.Success);
            return true;
        }
        finally
        {
            EndOperation();
        }
    }

    public Task<bool> CreatePairingCodeAsync(CancellationToken cancellationToken = default) =>
        CreatePairingCodeAsync(TelegramChatRole.Parent, cancellationToken);

    public async Task<bool> CreatePairingCodeAsync(
        TelegramChatRole role,
        CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        if (!IsTokenConfigured)
        {
            SetStatus("Сначала сохраните токен Telegram-бота.", StatusMessageKind.Warning);
            return false;
        }

        if (_linkedChats.Count >= MaxLinkedChats)
        {
            SetStatus(
                $"К боту уже привязано максимальное число чатов ({MaxLinkedChats}). Сначала отвяжите один из них.",
                StatusMessageKind.Warning);
            return false;
        }

        if (Status != TelegramBotStatus.Ready)
        {
            SetStatus(
                "Код привязки можно создать после успешной проверки токена.",
                StatusMessageKind.Warning);
            return false;
        }

        BeginOperation();
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.CreateTelegramPairingCodeAsync(role, _pin, cancellationToken))
                .ConfigureAwait(true);
            if (!response.Success || response.TelegramSettings is null)
            {
                SetStatus(
                    response.Success
                        ? "Служба не вернула состояние Telegram."
                        : AgentCommandRunner.GetErrorMessage(response),
                    StatusMessageKind.Error);
                return false;
            }

            ApplySnapshot(response.TelegramSettings);
            SetStatus(
                role == TelegramChatRole.Observer
                    ? "Код привязки чата наблюдателя создан."
                    : "Код привязки родительского чата создан.",
                StatusMessageKind.Success);
            return true;
        }
        finally
        {
            EndOperation();
        }
    }

    public bool CopyPairingCode()
    {
        if (IsBusy)
        {
            return false;
        }

        PurgeExpiredPairingCode();
        if (!HasPairingCode)
        {
            SetStatus(
                "Код привязки не создан или срок его действия истёк.",
                StatusMessageKind.Warning);
            return false;
        }

        try
        {
            _clipboard.SetText(_pairingCode);
        }
        catch (Exception)
        {
            SetStatus(
                "Не удалось скопировать код в буфер обмена.",
                StatusMessageKind.Error);
            return false;
        }

        SetStatus("Код скопирован в буфер обмена.", StatusMessageKind.Success);
        return true;
    }

    /// <summary>Открывает deep link привязки в системном обработчике (Telegram/браузер).</summary>
    public bool OpenPairingLink()
    {
        if (IsBusy)
        {
            return false;
        }

        PurgeExpiredPairingCode();
        var link = PairingDeepLink;
        if (link.Length == 0)
        {
            SetStatus(
                "Ссылка привязки не создана или срок её действия истёк.",
                StatusMessageKind.Warning);
            return false;
        }

        bool opened;
        try
        {
            opened = _linkService.TryOpen(link);
        }
        catch (Exception)
        {
            opened = false;
        }

        if (!opened)
        {
            SetStatus(
                "Не удалось открыть ссылку для привязки в браузере или Telegram.",
                StatusMessageKind.Error);
            return false;
        }

        SetStatus("Ссылка для привязки открыта.", StatusMessageKind.Success);
        return true;
    }

    public Task<bool> UnlinkChatAsync(CancellationToken cancellationToken = default) =>
        UnlinkChatAsync(linkId: null, cancellationToken);

    public async Task<bool> UnlinkChatAsync(
        string? linkId,
        CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        if (!IsChatLinked)
        {
            SetStatus("Чат Telegram ещё не привязан.", StatusMessageKind.Info);
            return false;
        }

        BeginOperation();
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.UnlinkTelegramChatAsync(linkId, _pin, cancellationToken))
                .ConfigureAwait(true);
            if (!response.Success || response.TelegramSettings is null)
            {
                SetStatus(
                    response.Success
                        ? "Служба не вернула состояние Telegram."
                        : AgentCommandRunner.GetErrorMessage(response),
                    StatusMessageKind.Error);
                return false;
            }

            ApplySnapshot(response.TelegramSettings);
            SetStatus(
                string.IsNullOrWhiteSpace(linkId)
                    ? "Все чаты Telegram отвязаны."
                    : "Чат Telegram отвязан.",
                StatusMessageKind.Success);
            return true;
        }
        finally
        {
            EndOperation();
        }
    }

    public async Task<bool> SaveNotificationSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        if (!TryParseNotificationThresholds(NotificationThresholdsText, out var thresholds, out var thresholdsError))
        {
            SetStatus(thresholdsError, StatusMessageKind.Warning);
            return false;
        }

        if (NotifyThresholds && thresholds.Count == 0)
        {
            SetStatus("Укажите хотя бы один порог уведомлений.", StatusMessageKind.Warning);
            return false;
        }

        if (!TryParseDailySummaryTime(DailySummaryTimeText, out var hour, out var minute))
        {
            SetStatus(
                "Время вечерней сводки должно быть в формате ЧЧ:ММ (например, 21:00).",
                StatusMessageKind.Warning);
            return false;
        }

        BeginOperation();
        try
        {
            var request = new SetTelegramNotificationSettingsRequest
            {
                Pin = _pin,
                NotifyThresholds = NotifyThresholds,
                NotificationThresholdMinutes = thresholds,
                NotifyLimitExhausted = NotifyLimitExhausted,
                NotifyDailySummary = NotifyDailySummary,
                DailySummaryHour = hour,
                DailySummaryMinute = minute,
                NotifyForbiddenLaunch = NotifyForbiddenLaunch,
            };
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.SetTelegramNotificationSettingsAsync(request, cancellationToken))
                .ConfigureAwait(true);
            if (!response.Success || response.TelegramSettings is null)
            {
                SetStatus(
                    response.Success
                        ? "Служба не вернула состояние Telegram."
                        : AgentCommandRunner.GetErrorMessage(response),
                    StatusMessageKind.Error);
                return false;
            }

            ApplySnapshot(response.TelegramSettings, applyNotificationSettings: true);
            SetStatus("Настройки уведомлений сохранены.", StatusMessageKind.Success);
            return true;
        }
        finally
        {
            EndOperation();
        }
    }

    public async Task<bool> SendTestMessageAsync(
        CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        if (!_isTokenConfigured)
        {
            SetStatus("Сначала сохраните токен Telegram-бота.", StatusMessageKind.Warning);
            return false;
        }

        if (_status != TelegramBotStatus.Ready)
        {
            SetStatus(
                "Тестовое сообщение можно отправить после успешной проверки токена.",
                StatusMessageKind.Warning);
            return false;
        }

        if (!_isChatLinked)
        {
            SetStatus("Сначала привяжите родительский чат.", StatusMessageKind.Warning);
            return false;
        }

        BeginOperation();
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.SendTelegramTestMessageAsync(_pin, cancellationToken))
                .ConfigureAwait(true);
            if (!response.Success || response.TelegramSettings is null)
            {
                SetStatus(
                    response.Success
                        ? "Служба не вернула состояние Telegram."
                        : AgentCommandRunner.GetErrorMessage(response),
                    StatusMessageKind.Error);
                return false;
            }

            ApplySnapshot(response.TelegramSettings);
            SetStatus(
                "Тестовое сообщение отправлено в привязанный чат.",
                StatusMessageKind.Success);
            return true;
        }
        finally
        {
            EndOperation();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _poller.Dispose();
    }

    private bool ShouldPoll => !_disposed && _isActive;

    private void BeginOperation()
    {
        _operationVersion++;
        IsBusy = true;
    }

    private void EndOperation()
    {
        IsBusy = false;
        UpdatePolling();
        UpdateCommandStates();
    }

    private void ApplySnapshot(
        IpcTelegramSettingsSnapshot snapshot,
        bool applyNotificationSettings = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var now = _timeProvider.GetUtcNow();
        _isTokenConfigured = snapshot.TokenConfigured;
        _status = snapshot.Status;
        _botUsername = snapshot.BotUsername;
        _lastError = snapshot.LastError;
        _pollingState = snapshot.PollingState;
        _lastPollingSuccessAtUtc = snapshot.LastPollingSuccessAtUtc;
        _lastPollingError = snapshot.LastPollingError;
        _lastPollingErrorAtUtc = snapshot.LastPollingErrorAtUtc;
        _availableCommands = snapshot.Commands is null ? [] : [.. snapshot.Commands];
        var linkedChats = snapshot.LinkedChats is { Count: > 0 }
            ? snapshot.LinkedChats
                .Select(chat => new TelegramChatItemViewModel(
                    chat.LinkId,
                    string.IsNullOrWhiteSpace(chat.Title) ? "Чат Telegram" : chat.Title,
                    chat.Role))
                .ToList()
            : snapshot.IsChatLinked
                ? [new TelegramChatItemViewModel(
                    "primary",
                    string.IsNullOrWhiteSpace(snapshot.LinkedChatTitle)
                        ? "Родительский чат"
                        : snapshot.LinkedChatTitle,
                    TelegramChatRole.Parent)]
                : [];
        _linkedChats = linkedChats;
        _isChatLinked = snapshot.IsChatLinked || linkedChats.Count > 0;
        _linkedChatTitle = snapshot.LinkedChatTitle ?? linkedChats.FirstOrDefault()?.Title;
        _pairingCodeRole = snapshot.PairingCodeRole;
        if (applyNotificationSettings || !_notificationSettingsDirty)
        {
            _notifyThresholds = snapshot.NotifyThresholds;
            _notificationThresholdsText = string.Join(
                ", ",
                snapshot.NotificationThresholdMinutes ?? [10, 5, 1]);
            _notifyLimitExhausted = snapshot.NotifyLimitExhausted;
            _notifyDailySummary = snapshot.NotifyDailySummary;
            _dailySummaryTimeText =
                $"{snapshot.DailySummaryHour.ToString("00", CultureInfo.InvariantCulture)}:" +
                $"{snapshot.DailySummaryMinute.ToString("00", CultureInfo.InvariantCulture)}";
            _notifyForbiddenLaunch = snapshot.NotifyForbiddenLaunch;
            _notificationSettingsDirty = false;
        }

        var code = snapshot.PairingCode?.Trim() ?? string.Empty;
        var expiresAt = snapshot.PairingCodeExpiresAtUtc;
        if (code.Length == 0
            || (expiresAt is { } expiry && now >= expiry))
        {
            code = string.Empty;
            expiresAt = null;
        }

        _pairingCode = code;
        _pairingCodeExpiresAtUtc = expiresAt;
        NotifySnapshotChanged();
        UpdateCommandStates();
    }

    private void PurgeExpiredPairingCode()
    {
        if (_pairingCode.Length == 0 || _pairingCodeExpiresAtUtc is not { } expiresAt)
        {
            return;
        }

        if (_timeProvider.GetUtcNow() < expiresAt)
        {
            return;
        }

        _pairingCode = string.Empty;
        _pairingCodeExpiresAtUtc = null;
        NotifySnapshotChanged();
        UpdateCommandStates();
        UpdatePolling();
    }

    private void NotifySnapshotChanged()
    {
        OnPropertyChanged(nameof(IsTokenConfigured));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsCheckingToken));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(HasPollingError));
        OnPropertyChanged(nameof(HasTokenError));
        OnPropertyChanged(nameof(BotUsernameText));
        OnPropertyChanged(nameof(HasBotUsername));
        OnPropertyChanged(nameof(TokenStatusTitle));
        OnPropertyChanged(nameof(TokenStatusDescription));
        OnPropertyChanged(nameof(TokenErrorText));
        OnPropertyChanged(nameof(PollingState));
        OnPropertyChanged(nameof(IsPollingActive));
        OnPropertyChanged(nameof(PollingStatusTitle));
        OnPropertyChanged(nameof(PollingStatusDescription));
        OnPropertyChanged(nameof(LastPollingSuccessText));
        OnPropertyChanged(nameof(LastPollingErrorText));
        OnPropertyChanged(nameof(HasLastPollingError));
        OnPropertyChanged(nameof(AvailableCommands));
        OnPropertyChanged(nameof(HasAvailableCommands));
        OnPropertyChanged(nameof(ApproverText));
        OnPropertyChanged(nameof(CanSendTestMessage));
        OnPropertyChanged(nameof(TestMessageHintText));
        OnPropertyChanged(nameof(IsChatLinked));
        OnPropertyChanged(nameof(IsChatUnlinked));
        OnPropertyChanged(nameof(LinkedChatText));
        OnPropertyChanged(nameof(LinkedChats));
        OnPropertyChanged(nameof(HasLinkedChats));
        OnPropertyChanged(nameof(HasParentChat));
        OnPropertyChanged(nameof(HasMultipleChats));
        OnPropertyChanged(nameof(PairingCodeRoleText));
        OnPropertyChanged(nameof(PairingCode));
        OnPropertyChanged(nameof(HasPairingCode));
        OnPropertyChanged(nameof(PairingCodeExpiresAtUtc));
        OnPropertyChanged(nameof(PairingCommandText));
        OnPropertyChanged(nameof(PairingDeepLink));
        OnPropertyChanged(nameof(PairingLinkText));
        OnPropertyChanged(nameof(HasPairingDeepLink));
        OnPropertyChanged(nameof(PairingCodeExpiryText));
        OnPropertyChanged(nameof(PairingHintText));
        OnPropertyChanged(nameof(CanCreatePairingCode));
        OnPropertyChanged(nameof(CanAddMoreChats));
        OnPropertyChanged(nameof(IsChatLimitReached));
        OnPropertyChanged(nameof(LinkedChatsSummaryText));
        OnPropertyChanged(nameof(NotifyThresholds));
        OnPropertyChanged(nameof(NotificationThresholdsText));
        OnPropertyChanged(nameof(NotifyLimitExhausted));
        OnPropertyChanged(nameof(NotifyDailySummary));
        OnPropertyChanged(nameof(DailySummaryTimeText));
        OnPropertyChanged(nameof(NotifyForbiddenLaunch));
    }

    private void UpdateCommandStates()
    {
        SaveTokenCommand.RaiseCanExecuteChanged();
        RemoveTokenCommand.RaiseCanExecuteChanged();
        CreatePairingCodeCommand.RaiseCanExecuteChanged();
        CreateObserverPairingCodeCommand.RaiseCanExecuteChanged();
        UnlinkChatLinkCommand.RaiseCanExecuteChanged();
        CopyPairingCodeCommand.RaiseCanExecuteChanged();
        OpenPairingLinkCommand.RaiseCanExecuteChanged();
        UnlinkChatCommand.RaiseCanExecuteChanged();
        SaveNotificationSettingsCommand.RaiseCanExecuteChanged();
        SendTestMessageCommand.RaiseCanExecuteChanged();
    }

    private void MarkNotificationSettingsDirty()
    {
        _notificationSettingsDirty = true;
    }

    private void UpdatePolling() => _poller.Update();

    private void StopPolling() => _poller.Stop();

    private void SetStatus(string message, StatusMessageKind kind)
    {
        StatusMessage = message;
        StatusKind = string.IsNullOrWhiteSpace(message) ? StatusMessageKind.None : kind;
    }

    private static string RedactToken(string message, string token) =>
        string.IsNullOrEmpty(token)
            ? message
            : message.Replace(token, "***", StringComparison.Ordinal);

    private static bool TryParseNotificationThresholds(
        string? text,
        out List<int> thresholds,
        out string error)
    {
        thresholds = [];
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var seen = new HashSet<int>();
        foreach (var part in text.Split(
                     [',', ';', ' ', '\t', '\r', '\n'],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
                || minutes is < 1 or > 1440)
            {
                thresholds = [];
                error = "Пороги уведомлений должны быть целыми числами от 1 до 1440 минут.";
                return false;
            }

            if (!seen.Add(minutes))
            {
                thresholds = [];
                error = "Пороги уведомлений не должны повторяться.";
                return false;
            }

            thresholds.Add(minutes);
        }

        thresholds.Sort((left, right) => right.CompareTo(left));
        return true;
    }

    private static bool TryParseDailySummaryTime(string? text, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Trim().Split(':');
        if (parts.Length != 2)
        {
            return false;
        }

        return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hour)
               && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minute)
               && hour is >= 0 and <= 23
               && minute is >= 0 and <= 59;
    }
}
