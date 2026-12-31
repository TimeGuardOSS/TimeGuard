using TimeGuard.Agent;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Ввод PIN для разблокировки защищённых разделов главного окна. Общая модель
/// для всех защищённых разделов: ввод только цифр до 8 символов, переключатель
/// «Показать PIN», проверка службой и хранение подтверждённого PIN до закрытия окна.
/// </summary>
public sealed class PinUnlockViewModel : ObservableObject
{
    private readonly IAgentServiceClient _client;
    private readonly AgentSessionInfo _session;
    private readonly Func<string, CancellationToken, Task>? _onUnlocked;
    private string _pin = string.Empty;
    private bool _showPin;
    private string _hint = "Введите PIN родителя, чтобы открыть раздел.";
    private string _error = string.Empty;
    private bool _isUnlocking;
    private string? _verifiedPin;

    public PinUnlockViewModel(
        AgentSessionInfo session,
        IAgentServiceClient client,
        Func<string, CancellationToken, Task>? onUnlocked = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _onUnlocked = onUnlocked;
        UnlockCommand = new AsyncRelayCommand(
            UnlockFromInputAsync,
            onError: ex => Error = ex.Message);
    }

    public bool IsAdministrator => _session.IsAdministrator;

    /// <summary>Доступ к защищённым разделам открыт: администратор или введён PIN.</summary>
    public bool IsUnlocked => IsAdministrator || _verifiedPin is not null;

    /// <summary>PIN, подтверждённый службой в этом окне; администратору не нужен.</summary>
    public string? VerifiedPin => _verifiedPin;

    /// <summary>Пояснение, какой раздел открывается вводом PIN.</summary>
    public string Hint
    {
        get => _hint;
        set => SetProperty(ref _hint, value ?? string.Empty);
    }

    /// <summary>Введённый PIN; допускаются только цифры и не более 8 символов.</summary>
    public string Pin
    {
        get => _pin;
        set => SetProperty(ref _pin, PinRules.Sanitize(value));
    }

    /// <summary>Показывать введённый PIN открытым текстом.</summary>
    public bool ShowPin
    {
        get => _showPin;
        set => SetProperty(ref _showPin, value);
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(_error);

    public bool IsUnlocking
    {
        get => _isUnlocking;
        private set => SetProperty(ref _isUnlocking, value);
    }

    /// <summary>Разблокировка защищённых разделов PIN из поля ввода.</summary>
    public AsyncRelayCommand UnlockCommand { get; }

    /// <summary>
    /// Проверяет PIN службой. Пустой PIN и неверная длина отклоняются локально;
    /// неверный или заблокированный PIN даёт текст ошибки службы в <see cref="Error"/>.
    /// </summary>
    public async Task<bool> UnlockAsync(
        string? pin,
        CancellationToken cancellationToken = default)
    {
        if (IsUnlocked)
        {
            return true;
        }

        if (IsUnlocking)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(pin))
        {
            Error = "Введите PIN.";
            return false;
        }

        // Не обрезаем слишком длинный ввод: PIN длиннее 8 цифр должен быть
        // отклонён, а не превращён в другой PIN.
        var normalized = pin.Trim();
        if (!PinRules.IsValid(normalized))
        {
            Error = "PIN должен содержать 4–8 цифр.";
            return false;
        }

        IsUnlocking = true;
        Error = string.Empty;
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.VerifyPinAsync(normalized, cancellationToken))
                .ConfigureAwait(true);
            if (!response.Success)
            {
                Error = AgentCommandRunner.GetErrorMessage(response);
                return false;
            }

            _verifiedPin = normalized;
            Pin = string.Empty;
            ShowPin = false;
            OnPropertyChanged(nameof(VerifiedPin));
            OnPropertyChanged(nameof(IsUnlocked));
            if (_onUnlocked is not null)
            {
                await _onUnlocked(normalized, cancellationToken).ConfigureAwait(true);
            }

            return true;
        }
        finally
        {
            IsUnlocking = false;
        }
    }

    /// <summary>Очищает поле ввода и ошибку при смене раздела.</summary>
    public void ClearInput()
    {
        Pin = string.Empty;
        ShowPin = false;
        Error = string.Empty;
    }

    /// <summary>Сбрасывает подтверждённый PIN (например, при закрытии окна).</summary>
    public void Lock()
    {
        ClearInput();
        if (_verifiedPin is null)
        {
            return;
        }

        _verifiedPin = null;
        OnPropertyChanged(nameof(VerifiedPin));
        OnPropertyChanged(nameof(IsUnlocked));
    }

    private async Task UnlockFromInputAsync()
    {
        await UnlockAsync(_pin).ConfigureAwait(true);
    }
}
