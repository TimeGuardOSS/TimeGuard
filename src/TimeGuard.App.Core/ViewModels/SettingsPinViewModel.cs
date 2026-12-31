using TimeGuard.Agent;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Services;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Секция PIN в настройках. Смена PIN разрешена только в сессии администратора
/// (так же, как в IPC-контракте службы); пароль никогда не логируется.
/// </summary>
public sealed class SettingsPinViewModel : ObservableObject
{
    private readonly IAgentServiceClient _client;
    private readonly AgentSessionInfo _session;
    private bool _hasPin;
    private string _currentPin = string.Empty;
    private string _newPin = string.Empty;
    private string _confirmNewPin = string.Empty;
    private bool _showPin;
    private string _statusMessage = string.Empty;
    private StatusMessageKind _statusKind = StatusMessageKind.None;

    public SettingsPinViewModel(IAgentServiceClient client, AgentSessionInfo session)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        ChangePinCommand = new AsyncRelayCommand(
            async () => await ChangePinAsync().ConfigureAwait(true),
            () => CanChangePin,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
    }

    public bool CanChangePin => _session.IsAdministrator;

    public bool HasPin
    {
        get => _hasPin;
        private set
        {
            if (SetProperty(ref _hasPin, value))
            {
                OnPropertyChanged(nameof(RequiresCurrentPin));
                OnPropertyChanged(nameof(Hint));
            }
        }
    }

    public bool RequiresCurrentPin => HasPin;

    public string Hint => !CanChangePin
        ? "Смена PIN доступна только в сеансе администратора."
        : HasPin
            ? "Чтобы изменить PIN, укажите текущий и новый PIN."
            : "PIN ещё не задан. Введите новый PIN (4–8 цифр).";

    public string CurrentPin
    {
        get => _currentPin;
        set => SetProperty(ref _currentPin, PinRules.Sanitize(value));
    }

    public string NewPin
    {
        get => _newPin;
        set => SetProperty(ref _newPin, PinRules.Sanitize(value));
    }

    public string ConfirmNewPin
    {
        get => _confirmNewPin;
        set => SetProperty(ref _confirmNewPin, PinRules.Sanitize(value));
    }

    /// <summary>Показывать введённые PIN открытым текстом.</summary>
    public bool ShowPin
    {
        get => _showPin;
        set => SetProperty(ref _showPin, value);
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

    public AsyncRelayCommand ChangePinCommand { get; }

    public void Initialize(IpcStatusSnapshot status, string? verifiedPin = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        _ = verifiedPin; // PIN ребёнка используется только защищёнными командами настроек.
        HasPin = status.Settings?.HasPin ?? false;
        CurrentPin = string.Empty;
        NewPin = string.Empty;
        ConfirmNewPin = string.Empty;
        ShowPin = false;
        SetStatus(string.Empty, StatusMessageKind.None);
    }

    public async Task<bool> ChangePinAsync(CancellationToken cancellationToken = default)
    {
        if (!CanChangePin)
        {
            SetStatus(
                "Смена PIN доступна только в сеансе администратора.",
                StatusMessageKind.Warning);
            return false;
        }

        if (string.IsNullOrEmpty(NewPin))
        {
            SetStatus("Введите новый PIN.", StatusMessageKind.Warning);
            return false;
        }

        if (!PinRules.IsValid(NewPin))
        {
            SetStatus("PIN должен содержать 4–8 цифр.", StatusMessageKind.Warning);
            return false;
        }

        if (!string.Equals(NewPin, ConfirmNewPin, StringComparison.Ordinal))
        {
            SetStatus("Новый PIN и подтверждение не совпадают.", StatusMessageKind.Warning);
            return false;
        }

        if (HasPin && string.IsNullOrEmpty(CurrentPin))
        {
            SetStatus("Введите текущий PIN.", StatusMessageKind.Warning);
            return false;
        }

        if (HasPin && !PinRules.IsValid(CurrentPin))
        {
            SetStatus("Текущий PIN должен содержать 4–8 цифр.", StatusMessageKind.Warning);
            return false;
        }

        var wasSet = HasPin;
        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.SetPinAsync(wasSet ? CurrentPin : null, NewPin, cancellationToken))
            .ConfigureAwait(true);
        if (!response.Success)
        {
            SetStatus(AgentCommandRunner.GetErrorMessage(response), StatusMessageKind.Error);
            return false;
        }

        HasPin = response.Status?.Settings?.HasPin ?? true;
        CurrentPin = string.Empty;
        NewPin = string.Empty;
        ConfirmNewPin = string.Empty;
        ShowPin = false;
        SetStatus(
            wasSet ? "PIN изменён." : "PIN установлен.",
            StatusMessageKind.Success);
        return true;
    }

    private void SetStatus(string message, StatusMessageKind kind)
    {
        StatusMessage = message;
        StatusKind = string.IsNullOrWhiteSpace(message) ? StatusMessageKind.None : kind;
    }
}
