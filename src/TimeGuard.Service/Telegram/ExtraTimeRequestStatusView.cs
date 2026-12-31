using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Статус заявки для проверки прав в IPC: SID создателя остаётся в службе и
/// не включается в снимок ответа.
/// </summary>
public sealed record ExtraTimeRequestStatusView(
    string RequesterSid,
    IpcExtraTimeRequestSnapshot Snapshot);
