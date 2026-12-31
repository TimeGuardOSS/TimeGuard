namespace TimeGuard.Service.Telegram;

/// <summary>
/// Согласованная пара «текущий токен и его поколение» для фонового цикла бота.
/// <see cref="TokenChanged"/> отменяется при смене или удалении токена, чтобы
/// немедленно прервать проверку и long polling старого токена.
/// </summary>
internal sealed record TelegramWorkState(
    string? Token,
    long Revision,
    CancellationToken TokenChanged);
