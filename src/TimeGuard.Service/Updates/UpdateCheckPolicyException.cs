namespace TimeGuard.Service.Updates;

/// <summary>
/// Update failure caused by a URL, host, redirect or asset policy violation.
/// Unlike transient download failures, this must not degrade to a manual fallback.
/// </summary>
public sealed class UpdateCheckPolicyException : UpdateCheckException
{
    public UpdateCheckPolicyException(string message)
        : base(message)
    {
    }
}
