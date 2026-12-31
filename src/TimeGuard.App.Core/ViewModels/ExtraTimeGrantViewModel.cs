using System.ComponentModel;
using System.Globalization;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Services;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Общая логика добавления дополнительного времени: форма минут и PIN,
/// локальная проверка, вызов <see cref="AgentStatusViewModel.GrantExtraTimeWithPinAsync"/>,
/// ошибка в форме и уведомление после успеха. В сессии ребёнка при доступном
/// Telegram-боте доступен запрос одобрения у родителя: форма отправляет заявку
/// без PIN, ждёт решения и опрашивает статус раз в две секунды.
/// Наследники определяют реакцию на успешное добавление (например, закрытие окна).
/// </summary>
public abstract class ExtraTimeGrantViewModel : ObservableObject, IDisposable
{
    internal static readonly TimeSpan ApprovalPollInterval = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan ApprovalCountdownInterval = TimeSpan.FromSeconds(1);

    private readonly IUserNotificationService _notifications;
    private readonly TimeProvider _timeProvider;
    private CancellationTokenSource? _approvalCancellation;
    private IpcExtraTimeRequestSnapshot? _approvalRequest;
    private bool _disposed;

    protected ExtraTimeGrantViewModel(
        AgentStatusViewModel status,
        IUserNotificationService notifications,
        TimeProvider? timeProvider = null)
    {
        Status = status ?? throw new ArgumentNullException(nameof(status));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _timeProvider = timeProvider ?? TimeProvider.System;
        Form = new ExtraTimeFormViewModel(requiresPin: !status.IsAdministrator);
        GrantCommand = new AsyncRelayCommand(
            () => GrantExtraTimeAsync(),
            () => CanModifyForm,
            onError: ex => Form.SetError(ex.Message));
        RequestApprovalCommand = new AsyncRelayCommand(
            () => RequestApprovalAsync(),
            () => CanModifyForm && CanRequestParentApproval,
            onError: ex => Form.SetError(ex.Message));
        CancelApprovalCommand = new AsyncRelayCommand(
            () => CancelApprovalAsync(),
            () => !_disposed && Form.IsWaitingForApproval && !Form.IsBusy,
            onError: ex => Form.SetError(ex.Message));
        Form.PropertyChanged += OnFormPropertyChanged;
        Status.PropertyChanged += OnStatusPropertyChanged;
    }

    public AgentStatusViewModel Status { get; }

    /// <summary>Поля формы: минуты, PIN, ошибка, выполнение и ожидание одобрения.</summary>
    public ExtraTimeFormViewModel Form { get; }

    public AsyncRelayCommand GrantCommand { get; }

    /// <summary>Отправляет заявку родителю в Telegram (только ребёнок и готовый бот).</summary>
    public AsyncRelayCommand RequestApprovalCommand { get; }

    /// <summary>Отменяет ожидающую заявку и обновляет её карточку в Telegram.</summary>
    public AsyncRelayCommand CancelApprovalCommand { get; }

    /// <summary>
    /// Удалённое одобрение доступно только ребёнку, когда Telegram-бот готов
    /// и родительский чат привязан.
    /// </summary>
    public bool CanRequestParentApproval =>
        !Status.IsAdministrator && Status.TelegramApprovalAvailable;

    private bool CanModifyForm => !_disposed && Form.IsIdle;

    /// <summary>Очищает поля ввода, ошибку и ожидание одобрения при повторном открытии окна.</summary>
    public void ClearInput()
    {
        StopApprovalPolling();
        _approvalRequest = null;
        Form.Reset();
        UpdateCommandStates();
    }

    /// <summary>
    /// Добавляет выбранное в форме количество минут. В сессии ребёнка проверяет
    /// формат минут и PIN локально и передаёт PIN в службу; при ошибке введённые
    /// значения остаются в форме для повтора.
    /// </summary>
    public async Task<OperationResult> GrantExtraTimeAsync(
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return OperationResult.Fail("Окно закрыто.");
        }

        if (Form.IsBusy)
        {
            return OperationResult.Fail("Операция уже выполняется.");
        }

        if (Form.IsWaitingForApproval)
        {
            return OperationResult.Fail("Запрос уже ожидает подтверждения родителя.");
        }

        if (!Form.Validate(out var minutes))
        {
            return OperationResult.Fail(Form.Error);
        }

        Form.IsBusy = true;
        try
        {
            var result = await Status
                .GrantExtraTimeWithPinAsync(Form.RequiresPin ? Form.Pin : null, minutes, cancellationToken)
                .ConfigureAwait(true);
            if (!result.Succeeded)
            {
                Form.SetError(result.ErrorMessage ?? "Не удалось добавить время.");
                return result;
            }

            Form.ClearPin();
            _notifications.ShowInfo("TimeGuard", $"Добавлено {ExtraTimeRules.FormatMinutes(minutes)}.");
            OnGranted();
            return result;
        }
        finally
        {
            Form.IsBusy = false;
        }
    }

    /// <summary>
    /// Отправляет заявку родителю на выбранное количество минут без PIN и после
    /// успешной отправки переводит форму в состояние ожидания с опросом статуса.
    /// </summary>
    public async Task<OperationResult> RequestApprovalAsync(
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return OperationResult.Fail("Окно закрыто.");
        }

        if (Form.IsBusy)
        {
            return OperationResult.Fail("Операция уже выполняется.");
        }

        if (Form.IsWaitingForApproval)
        {
            return OperationResult.Fail("Запрос уже ожидает подтверждения родителя.");
        }

        if (!CanRequestParentApproval)
        {
            return OperationResult.Fail("Удалённое одобрение через Telegram недоступно.");
        }

        if (!Form.ValidateMinutes(out var minutes))
        {
            return OperationResult.Fail(Form.Error);
        }

        Form.SetError(string.Empty);
        Form.IsBusy = true;
        try
        {
            var result = await Status
                .RequestExtraTimeApprovalAsync(minutes, cancellationToken)
                .ConfigureAwait(true);
            if (!result.Succeeded || result.Request is null)
            {
                var error = result.ErrorMessage ?? "Не удалось отправить запрос родителю.";
                Form.SetError(error);
                return OperationResult.Fail(error);
            }

            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return OperationResult.Cancel();
            }

            StartApprovalWaiting(result.Request);
            return OperationResult.Ok();
        }
        finally
        {
            Form.IsBusy = false;
            UpdateCommandStates();
        }
    }

    /// <summary>
    /// Отменяет ожидающую заявку: останавливает опрос, обновляет карточку в Telegram
    /// через службу и возвращает форму в доступное для нового запроса состояние.
    /// </summary>
    public async Task<OperationResult> CancelApprovalAsync(
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return OperationResult.Fail("Окно закрыто.");
        }

        if (!Form.IsWaitingForApproval || _approvalRequest is null)
        {
            return OperationResult.Fail("Нет активной заявки для отмены.");
        }

        if (Form.IsBusy)
        {
            return OperationResult.Fail("Операция уже выполняется.");
        }

        var request = _approvalRequest;
        Form.IsBusy = true;
        try
        {
            var result = await Status
                .CancelExtraTimeApprovalAsync(request.Id, cancellationToken)
                .ConfigureAwait(true);
            if (!result.Succeeded || result.Request is null)
            {
                var error = result.ErrorMessage ?? "Не удалось отменить заявку.";
                Form.SetError(error);
                return OperationResult.Fail(error);
            }

            var snapshot = result.Request;
            switch (snapshot.Status)
            {
                case ExtraTimeRequestStatus.Cancelled:
                    FinishApprovalWait(
                        "Заявка отменена. Время не добавлено — можно повторить запрос или добавить время по PIN.");
                    return OperationResult.Ok();

                case ExtraTimeRequestStatus.Expired:
                    FinishApprovalWait(
                        "Срок ожидания ответа родителя истёк. Время не добавлено — можно повторить запрос или добавить время по PIN.");
                    return OperationResult.Ok();

                case ExtraTimeRequestStatus.Approved:
                    await CompleteApprovalAsync(snapshot).ConfigureAwait(true);
                    return OperationResult.Ok();

                case ExtraTimeRequestStatus.Denied:
                    FinishApprovalWait(
                        "Родитель отклонил заявку. Время не добавлено — можно повторить запрос или добавить время по PIN.");
                    return OperationResult.Ok();

                default:
                    FinishApprovalWait(
                        "Заявка уже обработана. Можно повторить запрос или добавить время по PIN.");
                    return OperationResult.Ok();
            }
        }
        finally
        {
            Form.IsBusy = false;
            UpdateCommandStates();
        }
    }

    /// <summary>Останавливает опрос статуса и освобождает подписки при закрытии окна.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopApprovalPolling();
        _approvalRequest = null;
        Form.IsWaitingForApproval = false;
        Form.SetApprovalCountdown(string.Empty);
        Form.PropertyChanged -= OnFormPropertyChanged;
        Status.PropertyChanged -= OnStatusPropertyChanged;
        UpdateCommandStates();
        GC.SuppressFinalize(this);
    }

    /// <summary>Вызывается после успешного добавления времени и уведомления.</summary>
    protected virtual void OnGranted()
    {
    }

    private void StartApprovalWaiting(IpcExtraTimeRequestSnapshot request)
    {
        StopApprovalPolling();
        _approvalRequest = request;
        Form.IsWaitingForApproval = true;
        UpdateApprovalCountdown(request);
        var cancellation = new CancellationTokenSource();
        _approvalCancellation = cancellation;
        _ = RunApprovalPollLoopAsync(cancellation, request);
        _ = RunApprovalCountdownLoopAsync(cancellation, request);
    }

    private async Task RunApprovalCountdownLoopAsync(
        CancellationTokenSource cancellation,
        IpcExtraTimeRequestSnapshot request)
    {
        var token = cancellation.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(ApprovalCountdownInterval, _timeProvider, token).ConfigureAwait(true);
                if (token.IsCancellationRequested)
                {
                    break;
                }

                UpdateApprovalCountdown(request);
            }
        }
        catch (OperationCanceledException)
        {
            // Ожидание завершено или окно закрыто.
        }
        catch (ObjectDisposedException)
        {
            // Источник отмены уже освобождён после завершения ожидания.
        }
    }

    private void UpdateApprovalCountdown(IpcExtraTimeRequestSnapshot request)
    {
        if (!Form.IsWaitingForApproval)
        {
            return;
        }

        var remaining = request.ExpiresAtUtc - _timeProvider.GetUtcNow();
        if (remaining < TimeSpan.Zero)
        {
            remaining = TimeSpan.Zero;
        }

        var totalSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
        var value = TimeSpan.FromSeconds(totalSeconds);
        var formatted = totalSeconds >= 3600
            ? value.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : value.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
        Form.SetApprovalCountdown($"До истечения заявки: {formatted}");
    }

    private async Task RunApprovalPollLoopAsync(
        CancellationTokenSource cancellation,
        IpcExtraTimeRequestSnapshot request)
    {
        var token = cancellation.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(ApprovalPollInterval, _timeProvider, token).ConfigureAwait(true);
                if (token.IsCancellationRequested)
                {
                    break;
                }

                var result = await Status
                    .GetExtraTimeApprovalStatusAsync(request.Id, token)
                    .ConfigureAwait(true);
                if (token.IsCancellationRequested)
                {
                    break;
                }

                if (!result.Succeeded || result.Request is null)
                {
                    FinishApprovalWait(
                        result.ErrorMessage
                        ?? "Не удалось получить статус заявки. Можно повторить запрос или ввести PIN.");
                    return;
                }

                var snapshot = result.Request;
                switch (snapshot.Status)
                {
                    case ExtraTimeRequestStatus.Pending:
                        continue;

                    case ExtraTimeRequestStatus.Approved:
                        await CompleteApprovalAsync(snapshot).ConfigureAwait(true);
                        return;

                    case ExtraTimeRequestStatus.Denied:
                        FinishApprovalWait(
                            "Родитель отклонил заявку. Время не добавлено — можно повторить запрос или добавить время по PIN.");
                        return;

                    case ExtraTimeRequestStatus.Expired:
                        FinishApprovalWait(
                            "Срок ожидания ответа родителя истёк. Время не добавлено — можно повторить запрос или добавить время по PIN.");
                        return;

                    case ExtraTimeRequestStatus.Cancelled:
                        FinishApprovalWait(
                            "Заявка отменена. Время не добавлено — можно повторить запрос или добавить время по PIN.");
                        return;

                    default:
                        FinishApprovalWait(
                            "Получен неизвестный статус заявки. Можно повторить запрос или добавить время по PIN.");
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Закрытие окна или отмена ожидания — штатный сценарий.
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested && !_disposed)
            {
                FinishApprovalWait(
                    $"Не удалось получить статус заявки: {ex.Message} Можно повторить запрос или добавить время по PIN.");
            }
        }
        finally
        {
            if (!cancellation.IsCancellationRequested)
            {
                try
                {
                    cancellation.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Цикл уже завершён.
                }
            }

            if (ReferenceEquals(_approvalCancellation, cancellation))
            {
                _approvalCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private async Task CompleteApprovalAsync(IpcExtraTimeRequestSnapshot snapshot)
    {
        StopApprovalPolling();
        _approvalRequest = null;
        Form.SetApprovalCountdown(string.Empty);
        await Status.RefreshStatusAsync().ConfigureAwait(true);
        Form.IsWaitingForApproval = false;
        Form.ClearPin();
        Form.SetError(string.Empty);
        _notifications.ShowInfo(
            "TimeGuard",
            $"Родитель одобрил запрос: добавлено {ExtraTimeRules.FormatMinutes(snapshot.Minutes)}.");
        OnGranted();
        UpdateCommandStates();
    }

    private void FinishApprovalWait(string? errorMessage)
    {
        StopApprovalPolling();
        _approvalRequest = null;
        Form.IsWaitingForApproval = false;
        Form.SetApprovalCountdown(string.Empty);
        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            Form.SetError(errorMessage);
        }

        UpdateCommandStates();
    }

    private void StopApprovalPolling()
    {
        var cancellation = _approvalCancellation;
        _approvalCancellation = null;
        if (cancellation is null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Цикл опроса уже завершился и освободил источник отмены.
        }
    }

    private void OnFormPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExtraTimeFormViewModel.IsBusy)
            or nameof(ExtraTimeFormViewModel.IsWaitingForApproval))
        {
            UpdateCommandStates();
        }
    }

    private void OnStatusPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AgentStatusViewModel.TelegramApprovalAvailable))
        {
            OnPropertyChanged(nameof(CanRequestParentApproval));
            UpdateCommandStates();
        }
    }

    private void UpdateCommandStates()
    {
        GrantCommand.RaiseCanExecuteChanged();
        RequestApprovalCommand.RaiseCanExecuteChanged();
        CancelApprovalCommand.RaiseCanExecuteChanged();
    }
}
