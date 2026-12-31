namespace TimeGuard.Setup.Core.Installation;

/// <summary>Ошибка выполнения шага установки или удаления с понятным пользователю текстом.</summary>
public sealed class SetupOperationException : Exception
{
    public SetupOperationException(string message)
        : base(message)
    {
    }

    public SetupOperationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
