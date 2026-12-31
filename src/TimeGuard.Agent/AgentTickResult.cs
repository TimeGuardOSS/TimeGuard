namespace TimeGuard.Agent;

/// <summary>Итог одного шага цикла агента: телеметрия и опрос статуса службы.</summary>
public sealed record AgentTickResult(
    AgentTelemetrySendResult Telemetry,
    AgentStatusPollResult Status);
