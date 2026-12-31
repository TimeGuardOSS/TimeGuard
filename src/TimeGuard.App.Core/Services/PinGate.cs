using TimeGuard.Agent;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.Services;

public enum PinGateStatus
{
    Succeeded,
    Cancelled,
    Failed,
}

/// <summary>Результат подтверждения PIN и выполнения защищённого действия.</summary>
public sealed record PinGateResult(
    PinGateStatus Status,
    string? Pin,
    IpcResponse? Response,
    string? ErrorMessage)
{
    public bool Succeeded => Status == PinGateStatus.Succeeded;

    public static PinGateResult Ok(string pin, IpcResponse response) =>
        new(PinGateStatus.Succeeded, pin, response, null);

    public static PinGateResult Cancelled() =>
        new(PinGateStatus.Cancelled, null, null, null);

    public static PinGateResult Failed(string? errorMessage, IpcResponse? response = null) =>
        new(
            PinGateStatus.Failed,
            null,
            response,
            string.IsNullOrWhiteSpace(errorMessage) ? "Операция не выполнена." : errorMessage);
}

/// <summary>
/// Запрашивает PIN и повторяет защищённое действие, пока служба сообщает о неверном
/// PIN (`pin-invalid`). Неверные попытки учитывает служба; при блокировке
/// (`pin-locked`) или иной ошибке запрос прекращается.
/// </summary>
public sealed class PinGate
{
    private readonly IAgentServiceClient _client;
    private readonly IPinPromptService _prompt;

    public PinGate(IAgentServiceClient client, IPinPromptService prompt)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _prompt = prompt ?? throw new ArgumentNullException(nameof(prompt));
    }

    public async Task<PinGateResult> AuthorizeAsync(
        string title,
        string message,
        Func<string, Task<IpcResponse>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        string? lastError = null;
        while (true)
        {
            var pin = await _prompt.RequestPinAsync(
                new PinPromptRequest(title, message, lastError),
                cancellationToken).ConfigureAwait(false);
            if (pin is null)
            {
                return PinGateResult.Cancelled();
            }

            if (string.IsNullOrWhiteSpace(pin))
            {
                lastError = "Введите PIN.";
                continue;
            }

            if (!PinRules.IsValid(pin))
            {
                lastError = "PIN должен содержать 4–8 цифр.";
                continue;
            }

            var response = await AgentCommandRunner.ExecuteAsync(() => action(pin))
                .ConfigureAwait(false);
            if (response.Success)
            {
                return PinGateResult.Ok(pin, response);
            }

            if (response.ErrorCode == IpcErrorCodes.PinInvalid)
            {
                lastError = AgentCommandRunner.GetErrorMessage(response);
                continue;
            }

            return PinGateResult.Failed(AgentCommandRunner.GetErrorMessage(response), response);
        }
    }

    public Task<PinGateResult> VerifyAsync(
        string title,
        string message,
        CancellationToken cancellationToken = default) =>
        AuthorizeAsync(
            title,
            message,
            pin => _client.VerifyPinAsync(pin, cancellationToken),
            cancellationToken);
}
