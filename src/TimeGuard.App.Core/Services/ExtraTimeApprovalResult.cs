using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Итог операции с заявкой на удалённое одобрение: снимок заявки от службы
/// или понятная ошибка для формы дополнительного времени.
/// </summary>
public sealed record ExtraTimeApprovalResult(
    bool Succeeded,
    string? ErrorMessage,
    IpcExtraTimeRequestSnapshot? Request)
{
    public static ExtraTimeApprovalResult Ok(IpcExtraTimeRequestSnapshot request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new ExtraTimeApprovalResult(true, null, request);
    }

    public static ExtraTimeApprovalResult Fail(string errorMessage) =>
        new(
            false,
            string.IsNullOrWhiteSpace(errorMessage) ? "Операция не выполнена." : errorMessage,
            null);
}
