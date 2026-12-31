using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Операции агента с дополнительным временем и PIN: добавление минут с модальным
/// PIN или встроенным вводом, удалённая заявка через Telegram и ручная проверка
/// PIN. Вызывающий применяет полученный полный статус и отвечает за уведомления
/// об ошибках, переданные в конструктор.
/// </summary>
internal sealed class AgentStatusActions
{
    private readonly IAgentServiceClient _client;
    private readonly PinGate _pinGate;
    private readonly IUserNotificationService _notifications;
    private readonly bool _isAdministrator;
    private readonly Action<IpcStatusSnapshot> _applyFullStatus;

    public AgentStatusActions(
        IAgentServiceClient client,
        PinGate pinGate,
        IUserNotificationService notifications,
        bool isAdministrator,
        Action<IpcStatusSnapshot> applyFullStatus)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _pinGate = pinGate ?? throw new ArgumentNullException(nameof(pinGate));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _isAdministrator = isAdministrator;
        _applyFullStatus = applyFullStatus ?? throw new ArgumentNullException(nameof(applyFullStatus));
    }

    public async Task<OperationResult> GrantExtraTimeAsync(
        int minutes,
        CancellationToken cancellationToken)
    {
        if (!ExtraTimeRules.IsValid(minutes))
        {
            _notifications.ShowError("Дополнительное время", ExtraTimeRules.InvalidMinutesMessage);
            return OperationResult.Fail(ExtraTimeRules.InvalidMinutesMessage);
        }

        const string title = "Добавить время";
        IpcResponse response;
        if (_isAdministrator)
        {
            response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.GrantExtraTimeAsync(minutes, pin: null, cancellationToken))
                .ConfigureAwait(true);
            if (!response.Success)
            {
                var error = AgentCommandRunner.GetErrorMessage(response);
                _notifications.ShowError(title, error);
                return OperationResult.Fail(error);
            }
        }
        else
        {
            var gate = await _pinGate.AuthorizeAsync(
                    title,
                    $"Введите PIN, чтобы добавить {ExtraTimeRules.FormatMinutes(minutes)}.",
                    pin => _client.GrantExtraTimeAsync(minutes, pin, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(true);
            if (gate.Status == PinGateStatus.Cancelled)
            {
                return OperationResult.Cancel();
            }

            if (!gate.Succeeded)
            {
                var error = gate.ErrorMessage ?? "Не удалось добавить время.";
                _notifications.ShowError(title, error);
                return OperationResult.Fail(error);
            }

            response = gate.Response!;
        }

        if (response.Status is not null)
        {
            _applyFullStatus(response.Status);
        }

        _notifications.ShowInfo("TimeGuard", $"Добавлено {ExtraTimeRules.FormatMinutes(minutes)}.");
        return OperationResult.Ok();
    }

    public async Task<OperationResult> GrantExtraTimeWithPinAsync(
        string? pin,
        int minutes,
        CancellationToken cancellationToken)
    {
        if (!ExtraTimeRules.IsValid(minutes))
        {
            return OperationResult.Fail(ExtraTimeRules.InvalidMinutesMessage);
        }

        string? normalizedPin = null;
        if (!_isAdministrator)
        {
            if (string.IsNullOrWhiteSpace(pin))
            {
                return OperationResult.Fail("Введите PIN.");
            }

            normalizedPin = pin.Trim();
            if (!PinRules.IsValid(normalizedPin))
            {
                return OperationResult.Fail("PIN должен содержать 4–8 цифр.");
            }
        }

        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.GrantExtraTimeAsync(minutes, normalizedPin, cancellationToken))
            .ConfigureAwait(true);
        if (!response.Success)
        {
            return OperationResult.Fail(AgentCommandRunner.GetErrorMessage(response));
        }

        if (response.Status is not null)
        {
            _applyFullStatus(response.Status);
        }

        return OperationResult.Ok();
    }

    public async Task<ExtraTimeApprovalResult> RequestExtraTimeApprovalAsync(
        int minutes,
        CancellationToken cancellationToken)
    {
        if (!ExtraTimeRules.IsValid(minutes))
        {
            return ExtraTimeApprovalResult.Fail(ExtraTimeRules.InvalidMinutesMessage);
        }

        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.RequestExtraTimeApprovalAsync(minutes, cancellationToken))
            .ConfigureAwait(true);
        if (!response.Success)
        {
            return ExtraTimeApprovalResult.Fail(AgentCommandRunner.GetErrorMessage(response));
        }

        if (response.ExtraTimeRequest is null)
        {
            return ExtraTimeApprovalResult.Fail("Служба не вернула заявку на дополнительное время.");
        }

        return ExtraTimeApprovalResult.Ok(response.ExtraTimeRequest);
    }

    public async Task<ExtraTimeApprovalResult> GetExtraTimeApprovalStatusAsync(
        string requestId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(requestId))
        {
            return ExtraTimeApprovalResult.Fail("Не указан идентификатор заявки.");
        }

        var normalizedId = requestId.Trim();
        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.GetExtraTimeApprovalStatusAsync(normalizedId, cancellationToken))
            .ConfigureAwait(true);
        if (!response.Success)
        {
            return ExtraTimeApprovalResult.Fail(AgentCommandRunner.GetErrorMessage(response));
        }

        if (response.ExtraTimeRequest is null)
        {
            return ExtraTimeApprovalResult.Fail("Служба не вернула статус заявки.");
        }

        return ExtraTimeApprovalResult.Ok(response.ExtraTimeRequest);
    }

    public async Task<ExtraTimeApprovalResult> CancelExtraTimeApprovalAsync(
        string requestId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(requestId))
        {
            return ExtraTimeApprovalResult.Fail("Не указан идентификатор заявки.");
        }

        var normalizedId = requestId.Trim();
        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.CancelExtraTimeApprovalAsync(normalizedId, cancellationToken))
            .ConfigureAwait(true);
        if (!response.Success)
        {
            return ExtraTimeApprovalResult.Fail(AgentCommandRunner.GetErrorMessage(response));
        }

        if (response.ExtraTimeRequest is null)
        {
            return ExtraTimeApprovalResult.Fail("Служба не вернула статус заявки.");
        }

        return ExtraTimeApprovalResult.Ok(response.ExtraTimeRequest);
    }

    public async Task<OperationResult> VerifyPinAsync(CancellationToken cancellationToken)
    {
        if (_isAdministrator)
        {
            _notifications.ShowInfo("Ввод PIN", "В сеансе администратора PIN не требуется.");
            return OperationResult.Ok();
        }

        var gate = await _pinGate.VerifyAsync(
                "Ввод PIN",
                "Введите PIN TimeGuard.",
                cancellationToken)
            .ConfigureAwait(true);
        if (gate.Status == PinGateStatus.Cancelled)
        {
            return OperationResult.Cancel();
        }

        if (!gate.Succeeded)
        {
            var error = gate.ErrorMessage ?? "Не удалось проверить PIN.";
            _notifications.ShowError("Ввод PIN", error);
            return OperationResult.Fail(error);
        }

        _notifications.ShowInfo("Ввод PIN", "PIN подтверждён.");
        return OperationResult.Ok();
    }
}
