namespace TimeGuard.Service.Updates;

/// <summary>
/// Safe, user-visible update check failure. Messages are fixed English descriptions and
/// never contain tokens, URLs with secrets or raw remote content.
/// </summary>
public sealed class UpdateCheckException : Exception
{
    public UpdateCheckException(string message)
        : base(message)
    {
    }

    public UpdateCheckException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
