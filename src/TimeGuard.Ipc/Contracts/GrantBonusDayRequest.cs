namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Выдать безлимит на текущий логический день (до часа сброса). Доступно администратору
/// или по PIN. Заменяет активную паузу контроля.
/// </summary>
public sealed record GrantBonusDayRequest : PinProtectedRequest;
