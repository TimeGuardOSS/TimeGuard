namespace TimeGuard.Ipc.Contracts;

/// <summary>Досрочно снять безлимит на сегодня или паузу контроля. Доступно администратору или по PIN.</summary>
public sealed record CancelControlOverrideRequest : PinProtectedRequest;
