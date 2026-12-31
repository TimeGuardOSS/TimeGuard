using TimeGuard.Cli.Formatting;
using TimeGuard.Cli.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli;

/// <summary>Контекст выполнения команды: клиент канала, потоки вывода и общий PIN.</summary>
internal sealed class CliContext
{
    public CliContext(
        IIpcClient client,
        TextWriter output,
        TextWriter error,
        string? pin,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        Client = client;
        Output = output;
        Error = error;
        Pin = pin;
        CancellationToken = cancellationToken;
    }

    public IIpcClient Client { get; }

    public TextWriter Output { get; }

    public TextWriter Error { get; }

    public string? Pin { get; }

    public CancellationToken CancellationToken { get; }

    /// <summary>
    /// Отправляет запрос службе, печатает ошибку или обновлённый статус и возвращает
    /// соответствующий код возврата CLI.
    /// </summary>
    public Task<int> SendAsync(IpcRequest request, string? successMessage = null) =>
        SendCoreAsync(request, successMessage, requireStatus: true);

    /// <summary>
    /// Отправляет запрос, успешный ответ на который не содержит снимка статуса
    /// (например, телеметрия агента).
    /// </summary>
    public Task<int> SendAcceptedAsync(IpcRequest request, string? successMessage = null) =>
        SendCoreAsync(request, successMessage, requireStatus: false);

    private async Task<int> SendCoreAsync(
        IpcRequest request,
        string? successMessage,
        bool requireStatus)
    {
        ArgumentNullException.ThrowIfNull(request);

        IpcResponse response;
        try
        {
            response = await Client.SendAsync(request, CancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Error.WriteLine(
                "Служба TimeGuard не отвечает: истёк таймаут подключения к именованному каналу. " +
                "Убедитесь, что служба TimeGuardSvc запущена.");
            return CliExitCodes.ServiceUnavailable;
        }
        catch (UnauthorizedAccessException)
        {
            Error.WriteLine(
                "Нет доступа к именованному каналу службы TimeGuard. " +
                "Проверьте права пользователя и доступность службы TimeGuardSvc.");
            return CliExitCodes.ServiceUnavailable;
        }
        catch (InvalidDataException ex)
        {
            Error.WriteLine($"Служба TimeGuard вернула некорректный ответ: {ex.Message}");
            return CliExitCodes.ServiceUnavailable;
        }
        catch (IOException ex)
        {
            Error.WriteLine(
                $"Не удалось связаться со службой TimeGuard по именованному каналу: {ex.Message}");
            return CliExitCodes.ServiceUnavailable;
        }

        if (!response.Success)
        {
            Error.WriteLine(ServiceErrorFormatter.Format(response));
            return CliExitCodes.ServiceError;
        }

        if (requireStatus && response.Status is null)
        {
            Error.WriteLine("Служба TimeGuard вернула успешный ответ без снимка статуса.");
            return CliExitCodes.ServiceUnavailable;
        }

        if (!string.IsNullOrEmpty(successMessage))
        {
            Output.WriteLine(successMessage);
        }

        if (response.Status is not null)
        {
            StatusFormatter.Write(Output, response.Status);
        }

        return CliExitCodes.Success;
    }
}
