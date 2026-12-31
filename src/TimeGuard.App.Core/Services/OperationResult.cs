namespace TimeGuard.App.Core.Services;

/// <summary>Локальные коды ошибок операций агента, не приходящие от службы.</summary>
public static class AppErrorCodes
{
    public const string TransportError = "transport-error";
    public const string InternalError = "internal-error";
}

/// <summary>Итог операции интерфейса агента для отображения и тестов.</summary>
public sealed record OperationResult(bool Succeeded, bool Cancelled, string? ErrorMessage)
{
    public static OperationResult Ok() => new(true, false, null);

    public static OperationResult Cancel() => new(false, true, null);

    public static OperationResult Fail(string errorMessage) =>
        new(false, false, string.IsNullOrWhiteSpace(errorMessage) ? "Операция не выполнена." : errorMessage);
}
