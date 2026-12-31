using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Безопасный вызов IPC для UI: транспортные ошибки и пустой ответ преобразуются
/// в <see cref="IpcResponse"/> с понятным сообщением, чтобы ViewModel не падал.
/// </summary>
public static class AgentCommandRunner
{
    public static async Task<IpcResponse> ExecuteAsync(Func<Task<IpcResponse>> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            var response = await call().ConfigureAwait(false);
            return response ?? IpcResponse.Error(
                AppErrorCodes.InternalError,
                "Служба вернула пустой ответ.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var details = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            return IpcResponse.Error(
                AppErrorCodes.TransportError,
                $"Не удалось связаться со службой TimeGuard: {details}");
        }
    }

    public static string GetErrorMessage(IpcResponse? response)
    {
        if (response is null)
        {
            return "Служба не ответила.";
        }

        if (!string.IsNullOrWhiteSpace(response.ErrorMessage))
        {
            return response.ErrorMessage;
        }

        if (!string.IsNullOrWhiteSpace(response.ErrorCode))
        {
            return $"Ошибка службы: {response.ErrorCode}.";
        }

        return "Операция не выполнена.";
    }
}
