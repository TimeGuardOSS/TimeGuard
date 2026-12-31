namespace TimeGuard.Service.Enforcement;

/// <summary>Итог попытки завершения процесса и код ошибки Windows (если есть).</summary>
public sealed record ProcessTerminationResult(ProcessTerminationOutcome Outcome, int ErrorCode = 0);
