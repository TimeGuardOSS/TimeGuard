using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Formatting;

/// <summary>Понятное описание ошибки, которую вернула служба по именованному каналу.</summary>
internal static class ServiceErrorFormatter
{
    public static string Format(IpcResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var code = string.IsNullOrWhiteSpace(response.ErrorCode)
            ? "error"
            : response.ErrorCode!;
        var message = string.IsNullOrWhiteSpace(response.ErrorMessage)
            ? "служба вернула ошибку без описания."
            : response.ErrorMessage!;
        var hint = code switch
        {
            IpcErrorCodes.PinRequired => " Укажите PIN параметром --pin <PIN>.",
            _ => string.Empty,
        };

        return $"Служба отклонила команду [{code}]: {message}{hint}";
    }
}
