using Microsoft.Extensions.Logging;
using TimeGuard.Service.Logging;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Диспетчер одного обновления Telegram: callback-запросы заявок и навигации,
/// привязка чата по /start и текстовые команды привязанного чата. Не управляет long
/// polling, offset и backoff — это остаётся в <see cref="TelegramBotWorker"/>.
/// </summary>
internal sealed class TelegramUpdateDispatcher
{
    private readonly TelegramBotService _service;
    private readonly ITelegramBotClient _client;
    private readonly IExtraTimeRequestService? _requestService;
    private readonly TelegramBotCommandService? _commandService;
    private readonly ILogger? _logger;

    public TelegramUpdateDispatcher(
        TelegramBotService service,
        ITelegramBotClient client,
        IExtraTimeRequestService? requestService = null,
        TelegramBotCommandService? commandService = null,
        ILogger? logger = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _requestService = requestService;
        _commandService = commandService;
        _logger = logger;
    }

    public async Task DispatchAsync(
        string token,
        TelegramUpdate update,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentNullException.ThrowIfNull(update);

        if (update.CallbackQuery is { } callbackQuery)
        {
            if (TelegramBotCallbackData.IsNavigation(callbackQuery.Data))
            {
                await HandleNavigationCallbackAsync(token, callbackQuery, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            if (_requestService is not null)
            {
                await _requestService
                    .HandleCallbackAsync(token, callbackQuery, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            await TryAnswerCallbackUnavailableAsync(token, callbackQuery, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var message = update.Message;
        if (message is null
            || message.Chat is null
            || message.Chat.Id == 0)
        {
            return;
        }

        if (TryParseStartCommand(message.Text, out var code))
        {
            if (code is null)
            {
                var startReply = _service.IsLinkedChatForToken(token, message.Chat.Id)
                    ? "✅ <b>Чат уже привязан к TimeGuard.</b>\n\n" +
                      "Доступные команды: /status, /today, /week, /limits, /apps, /help."
                    : "🔗 <b>Чат ещё не привязан к TimeGuard.</b>\n\n" +
                      "Откройте TimeGuard → «Настройки» → «Telegram», нажмите «Создать новый код» " +
                      "и отправьте сюда код привязки командой:\n<code>/start &lt;код&gt;</code>\n\n" +
                      "Без кода бот не сможет присылать заявки и отвечать на команды.";
                cancellationToken.ThrowIfCancellationRequested();
                await _client.SendMessageAsync(
                        token,
                        message.Chat.Id,
                        startReply,
                        inlineKeyboard: null,
                        parseMode: TelegramParseMode.Html,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            var outcome = _service.TryLinkChatForToken(
                token,
                code,
                message.Chat.Id,
                ResolveChatTitle(message));
            var reply = outcome switch
            {
                TelegramPairingOutcome.Linked =>
                    "✅ <b>Чат привязан к TimeGuard.</b>\n" +
                    "Сюда будут приходить уведомления; родительский чат также получает заявки " +
                    "на дополнительное время.",
                TelegramPairingOutcome.InvalidCode
                    or TelegramPairingOutcome.ExpiredCode
                    or TelegramPairingOutcome.AlreadyLinked =>
                    "⚠️ Код привязки недействителен или истёк.",
                TelegramPairingOutcome.LimitReached =>
                    $"⚠️ Достигнут предел привязанных чатов ({TelegramSettings.MaxLinkedChats}). " +
                    "Отвяжите один из чатов в настройках TimeGuard.",
                _ => null,
            };

            if (reply is null)
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            await _client.SendMessageAsync(
                    token,
                    message.Chat.Id,
                    reply,
                    inlineKeyboard: null,
                    parseMode: TelegramParseMode.Html,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (_requestService is not null
            && await _requestService
                .HandleCustomMinutesMessageAsync(token, message, cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        if (_commandService is null)
        {
            return;
        }

        if (TelegramBotCommandService.TryParseCommand(message.Text, out var command)
            && command is "/status" or "/today" or "/week" or "/apps"
            && _service.IsLinkedChatForToken(token, message.Chat.Id))
        {
            await TrySendChatActionAsync(token, message.Chat.Id, cancellationToken).ConfigureAwait(false);
        }

        var commandReply = _commandService.TryBuildReply(token, message.Chat.Id, message.Text);
        if (commandReply is null)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (commandReply.ChartPng is { Length: > 0 } chart)
        {
            var caption = TelegramMessageFormatter.TruncateHtml(
                commandReply.Text,
                TelegramMessageFormatter.MaxCaptionLength);
            await _client.SendPhotoAsync(
                    token,
                    message.Chat.Id,
                    chart,
                    commandReply.ChartFileName ?? "timeguard-chart.png",
                    caption,
                    commandReply.InlineKeyboard,
                    TelegramParseMode.Html,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var text = TelegramMessageFormatter.TruncateHtml(
                commandReply.Text,
                TelegramMessageFormatter.MaxTextLength);
            await _client.SendMessageAsync(
                    token,
                    message.Chat.Id,
                    text,
                    commandReply.InlineKeyboard,
                    parseMode: TelegramParseMode.Html,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task HandleNavigationCallbackAsync(
        string token,
        TelegramCallbackQuery callbackQuery,
        CancellationToken cancellationToken)
    {
        var queryId = callbackQuery.Id;
        if (string.IsNullOrWhiteSpace(queryId))
        {
            _logger?.LogWarning("Получено нажатие навигационной кнопки без идентификатора callback-запроса.");
            return;
        }

        if (_commandService is null
            || !TelegramBotCallbackData.TryParse(callbackQuery.Data, out var view))
        {
            await TryAnswerCallbackAsync(token, queryId, "Действие недоступно.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var chatId = callbackQuery.Message?.Chat?.Id ?? 0;
        var messageId = callbackQuery.Message?.MessageId ?? 0;
        if (chatId == 0 || !_service.IsLinkedChatForToken(token, chatId))
        {
            await TryAnswerCallbackAsync(token, queryId, "Действие недоступно.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await TrySendChatActionAsync(token, chatId, cancellationToken).ConfigureAwait(false);
        var reply = _commandService.TryBuildCallbackReply(token, chatId, view);
        if (reply is null)
        {
            await TryAnswerCallbackAsync(token, queryId, "Действие недоступно.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (messageId <= 0)
        {
            await TryAnswerCallbackAsync(token, queryId, "Сообщение недоступно.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var hasPhoto = callbackQuery.Message?.Photo is { Count: > 0 };
            if (hasPhoto)
            {
                var caption = TelegramMessageFormatter.TruncateHtml(
                    reply.Text,
                    TelegramMessageFormatter.MaxCaptionLength);
                if (reply.ChartPng is { Length: > 0 } chart)
                {
                    await _client.EditMessageMediaAsync(
                            token,
                            chatId,
                            messageId,
                            chart,
                            reply.ChartFileName ?? "timeguard-chart.png",
                            caption,
                            reply.InlineKeyboard,
                            TelegramParseMode.Html,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await _client.EditMessageCaptionAsync(
                            token,
                            chatId,
                            messageId,
                            caption,
                            reply.InlineKeyboard,
                            TelegramParseMode.Html,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            else
            {
                var text = TelegramMessageFormatter.TruncateHtml(
                    reply.Text,
                    TelegramMessageFormatter.MaxTextLength);
                await _client.EditMessageTextAsync(
                        token,
                        chatId,
                        messageId,
                        text,
                        reply.InlineKeyboard,
                        parseMode: TelegramParseMode.Html,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (TelegramBotApiException ex) when (ex.IsMessageNotModified)
        {
            // Повторное нажатие с тем же содержимым — не ошибка доставки.
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "Не удалось обновить сообщение Telegram-бота: {Reason}",
                TelegramSecretRedactor.Redact(ex.Message, token));
            await TryAnswerCallbackAsync(token, queryId, "Не удалось обновить сообщение.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await TryAnswerCallbackAsync(token, queryId, TelegramBotCallbackData.GetToast(view), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task TrySendChatActionAsync(
        string token,
        long chatId,
        CancellationToken cancellationToken)
    {
        try
        {
            await _client.SendChatActionAsync(token, chatId, "typing", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(
                "Не удалось отправить действие typing в Telegram: {Reason}",
                TelegramSecretRedactor.Redact(ex.Message, token));
        }
    }

    private async Task TryAnswerCallbackUnavailableAsync(
        string token,
        TelegramCallbackQuery callbackQuery,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(callbackQuery.Id))
        {
            return;
        }

        await TryAnswerCallbackAsync(token, callbackQuery.Id, "Действие недоступно.", cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task TryAnswerCallbackAsync(
        string token,
        string queryId,
        string? text,
        CancellationToken cancellationToken)
    {
        try
        {
            await _client.AnswerCallbackQueryAsync(token, queryId, text, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "Не удалось подтвердить нажатие кнопки в Telegram: {Reason}",
                TelegramSecretRedactor.Redact(ex.Message, token));
        }
    }

    internal static bool TryParseStartCommand(string? text, out string? code)
    {
        code = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var command = parts[0];
        var atIndex = command.IndexOf('@');
        if (atIndex >= 0)
        {
            command = command[..atIndex];
        }

        if (!string.Equals(command, "/start", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        code = parts.Length >= 2 ? parts[1] : null;
        return true;
    }

    private static string? ResolveChatTitle(TelegramMessage message)
    {
        var chat = message.Chat;
        if (!string.IsNullOrWhiteSpace(chat.Title))
        {
            return chat.Title;
        }

        if (!string.IsNullOrWhiteSpace(chat.Username))
        {
            return "@" + chat.Username.TrimStart('@');
        }

        var from = message.From;
        if (!string.IsNullOrWhiteSpace(from?.FirstName))
        {
            return from.FirstName;
        }

        if (!string.IsNullOrWhiteSpace(from?.Username))
        {
            return "@" + from.Username.TrimStart('@');
        }

        return null;
    }
}
