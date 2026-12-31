using TimeGuard.Core;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class ExtraTimeRequestServiceTests
{
    private const string TokenA = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const string TokenB = "987654321:ZYXWVUTSRQPONMLKJIHGFEDCBA_987654321-zyx";
    private const long ChatId = 987654321;
    private const string ChildSid = "S-1-5-21-1000-2000-3000-1001";

    private static TelegramSettings LinkedSettings() => new()
    {
        Token = TokenA,
        BotUsername = "TimeGuardTestBot",
        ChatId = ChatId,
        ChatTitle = "Родитель",
    };

    private static TelegramBotTestContext CreateReadyContext(
        ExtraTimeRequestsData? initialRequests = null,
        TelegramOptions? options = null)
    {
        var context = new TelegramBotTestContext(
            initialSettings: LinkedSettings(),
            initialRequests: initialRequests,
            options: options);
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");
        return context;
    }

    private static TelegramCallbackQuery Callback(
        string data,
        long chatId = ChatId,
        long messageId = 1,
        string id = "cb-1") =>
        new()
        {
            Id = id,
            Data = data,
            From = new TelegramUser { Id = 100, IsBot = false, FirstName = "Родитель" },
            Message = new TelegramMessage
            {
                MessageId = messageId,
                Chat = new TelegramChat { Id = chatId, Type = "private" },
            },
        };

    [Fact]
    public void CreateRequest_rejects_when_telegram_is_not_available()
    {
        using var context = new TelegramBotTestContext();

        var exception = Assert.Throws<InvalidOperationException>(
            () => context.RequestsService.CreateRequest(ChildSid, "Иван", 15));

        Assert.Contains("Telegram", exception.Message);
        Assert.Empty(context.Client.SentMessages);
        Assert.Empty(context.LoadRequests().Requests);
    }

    [Fact]
    public void CreateRequest_rejects_when_chat_is_not_linked_even_if_token_is_valid()
    {
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings { Token = TokenA });
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");

        Assert.Throws<InvalidOperationException>(
            () => context.RequestsService.CreateRequest(ChildSid, "Иван", 15));
        Assert.Empty(context.Client.SentMessages);
        Assert.Empty(context.LoadRequests().Requests);
    }

    [Fact]
    public void CreateRequest_sends_message_with_details_and_buttons_and_persists_message_id()
    {
        using var context = CreateReadyContext();
        context.RuntimeState.Status = new TimeGuardStatus(
            new DateOnly(2026, 12, 28),
            TimeSpan.FromHours(3),
            TimeSpan.FromMinutes(90),
            TimeSpan.FromMinutes(90),
            IsExhausted: false,
            ClockRollbackDetected: false,
            new Dictionary<string, long>(),
            DayChanged: false);

        var snapshot = context.RequestsService.CreateRequest(ChildSid, "Иван", 25);

        Assert.NotEmpty(snapshot.Id);
        Assert.Equal(25, snapshot.Minutes);
        Assert.Equal(ExtraTimeRequestStatus.Pending, snapshot.Status);
        Assert.Equal(context.Time.UtcNow, snapshot.CreatedAtUtc);
        Assert.Equal(context.Time.UtcNow.AddMinutes(10), snapshot.ExpiresAtUtc);
        Assert.Null(snapshot.DecidedAtUtc);

        var sent = Assert.Single(context.Client.SentMessages);
        Assert.Equal(TokenA, sent.Token);
        Assert.Equal(ChatId, sent.ChatId);
        Assert.Equal(TelegramParseMode.Html, sent.ParseMode);
        Assert.Contains("<b>Иван</b>", sent.Text);
        Assert.Contains("+25 мин", sent.Text);
        Assert.Contains("Остаток: 1 ч 30 мин — это 50% лимита", sent.Text);
        Assert.Contains("▓▓▓░░░", sent.Text);
        Assert.Contains("До сброса: 18 ч (в 04:00)", sent.Text);
        Assert.Contains("После одобрения останется: 1 ч 55 мин", sent.Text);
        Assert.Contains("Заявка действует ещё: 10 мин (до 10:10)", sent.Text);
        Assert.Contains("Лимит: 3 ч", sent.Text);
        Assert.Contains("Израсходовано: 1 ч 30 мин", sent.Text);
        var rows = sent.Keyboard!;
        Assert.Equal(3, rows.Count);
        Assert.Collection(
            rows[0],
            button =>
            {
                Assert.Equal("Одобрить +25", button.Text);
                Assert.Equal(ExtraTimeCallbackData.ForApprove(snapshot.Id, 25), button.CallbackData);
            });
        Assert.Collection(
            rows[1],
            button =>
            {
                Assert.Equal("+15", button.Text);
                Assert.Equal(ExtraTimeCallbackData.ForApprove(snapshot.Id, 15), button.CallbackData);
            },
            button =>
            {
                Assert.Equal("+30", button.Text);
                Assert.Equal(ExtraTimeCallbackData.ForApprove(snapshot.Id, 30), button.CallbackData);
            },
            button =>
            {
                Assert.Equal("+60", button.Text);
                Assert.Equal(ExtraTimeCallbackData.ForApprove(snapshot.Id, 60), button.CallbackData);
            });
        Assert.Collection(
            rows[2],
            button =>
            {
                Assert.Equal("Другое", button.Text);
                Assert.Equal(ExtraTimeCallbackData.ForOther(snapshot.Id), button.CallbackData);
            },
            button =>
            {
                Assert.Equal("Отклонить", button.Text);
                Assert.Equal(ExtraTimeCallbackData.ForDeny(snapshot.Id), button.CallbackData);
            });

        var stored = Assert.Single(context.LoadRequests().Requests);
        Assert.Equal(snapshot.Id, stored.Request.Id);
        Assert.Equal(ChildSid, stored.Request.RequesterSid);
        Assert.Equal(25, stored.Request.Minutes);
        Assert.Equal(1, stored.TelegramMessageId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1441)]
    public void CreateRequest_validates_minutes(int minutes)
    {
        using var context = CreateReadyContext();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => context.RequestsService.CreateRequest(ChildSid, "Иван", minutes));
        Assert.Empty(context.Client.SentMessages);
        Assert.Empty(context.LoadRequests().Requests);
    }

    [Fact]
    public void Repeat_request_by_same_user_returns_active_request_without_new_message()
    {
        using var context = CreateReadyContext();
        var first = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        context.Time.Advance(TimeSpan.FromMinutes(2));

        var second = context.RequestsService.CreateRequest(ChildSid, "Иван", 30);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(15, second.Minutes);
        Assert.Equal(first.ExpiresAtUtc, second.ExpiresAtUtc);
        Assert.Single(context.Client.SentMessages);
        Assert.Single(context.LoadRequests().Requests);
    }

    [Fact]
    public async Task Hourly_limit_allows_three_requests_and_rejects_fourth()
    {
        using var context = CreateReadyContext();

        for (var i = 0; i < 3; i++)
        {
            var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
            await context.RequestsService.HandleCallbackAsync(
                TokenA,
                Callback(ExtraTimeCallbackData.ForDeny(request.Id), id: $"cb-{i}"));
            context.Time.Advance(TimeSpan.FromSeconds(10));
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => context.RequestsService.CreateRequest(ChildSid, "Иван", 15));

        Assert.Contains("3", exception.Message);
        Assert.Equal(3, context.Client.SentMessages.Count);
        Assert.Equal(3, context.LoadRequests().Requests.Count);

        context.Time.Advance(TimeSpan.FromHours(1));
        var next = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        Assert.Equal(ExtraTimeRequestStatus.Pending, next.Status);
    }

    [Fact]
    public async Task Approval_callback_grants_time_once_edits_message_and_repeat_click_is_idempotent()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 25);
        var data = ExtraTimeCallbackData.ForApprove(request.Id);

        await context.RequestsService.HandleCallbackAsync(TokenA, Callback(data, id: "cb-approve"));

        Assert.Equal(1, context.RuntimeState.GrantCalls);
        Assert.Equal([TimeSpan.FromMinutes(25)], context.RuntimeState.GrantedExtras);
        var edited = Assert.Single(context.Client.EditedMessages);
        Assert.Equal(TokenA, edited.Token);
        Assert.Equal(ChatId, edited.ChatId);
        Assert.Equal(1, edited.MessageId);
        Assert.Equal(TelegramParseMode.Html, edited.ParseMode);
        Assert.Contains("✅ <b>Одобрено</b>: +25 мин", edited.Text);
        Assert.Contains("Заявитель: Иван", edited.Text);
        Assert.Contains("Просил: +25 мин", edited.Text);
        Assert.Contains("Решил: Родитель", edited.Text);
        Assert.Contains("Время решения: 10:00", edited.Text);
        Assert.Contains("Остаток после решения:", edited.Text);
        Assert.Contains("Лимит:", edited.Text);
        Assert.Null(edited.Keyboard);
        var answered = Assert.Single(context.Client.AnsweredCallbacks);
        Assert.Equal("cb-approve", answered.CallbackQueryId);
        Assert.Equal("Одобрено.", answered.Text);

        var status = context.RequestsService.GetRequestStatus(request.Id);
        Assert.NotNull(status);
        Assert.Equal(ExtraTimeRequestStatus.Approved, status!.Snapshot.Status);
        Assert.Equal(context.Time.UtcNow, status.Snapshot.DecidedAtUtc);
        Assert.Equal(ChildSid, status.RequesterSid);

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(data, id: "cb-repeat-approve"));
        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(ExtraTimeCallbackData.ForDeny(request.Id), id: "cb-late-deny"));

        Assert.Equal(1, context.RuntimeState.GrantCalls);
        Assert.Single(context.Client.EditedMessages);
        Assert.Equal(ExtraTimeRequestStatus.Approved,
            context.RequestsService.GetRequestStatus(request.Id)!.Snapshot.Status);
        Assert.Equal(3, context.Client.AnsweredCallbacks.Count);
        Assert.Contains("уже одобрена", context.Client.AnsweredCallbacks[1].Text);
    }

    [Fact]
    public async Task Deny_callback_denies_request_edits_message_and_never_grants_time()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(ExtraTimeCallbackData.ForDeny(request.Id), id: "cb-deny"));

        Assert.Equal(0, context.RuntimeState.GrantCalls);
        var edited = Assert.Single(context.Client.EditedMessages);
        Assert.Equal(TelegramParseMode.Html, edited.ParseMode);
        Assert.Contains("❌ <b>Отклонено</b>", edited.Text);
        Assert.Contains("Заявитель: Иван", edited.Text);
        Assert.Contains("Просил: +15 мин", edited.Text);
        Assert.Contains("Решил: Родитель", edited.Text);
        Assert.Contains("Время решения: 10:00", edited.Text);
        Assert.Contains("Остаток не изменился:", edited.Text);
        Assert.Null(edited.Keyboard);
        Assert.Equal(ExtraTimeRequestStatus.Denied,
            context.RequestsService.GetRequestStatus(request.Id)!.Snapshot.Status);
        Assert.Equal("cb-deny", Assert.Single(context.Client.AnsweredCallbacks).CallbackQueryId);
    }

    [Fact]
    public void CancelRequest_cancels_pending_request_and_edits_card_with_context()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 25);

        var snapshot = context.RequestsService.CancelRequest(" " + request.Id + " ", ChildSid);

        Assert.Equal(request.Id, snapshot.Id);
        Assert.Equal(ExtraTimeRequestStatus.Cancelled, snapshot.Status);
        Assert.NotNull(snapshot.DecidedAtUtc);
        var stored = Assert.Single(context.LoadRequests().Requests).Request;
        Assert.Equal(ExtraTimeRequestStatus.Cancelled, stored.Status);
        var edited = Assert.Single(context.Client.EditedMessages);
        Assert.Equal(1, edited.MessageId);
        Assert.Equal(TelegramParseMode.Html, edited.ParseMode);
        Assert.Contains("🚫 <b>Заявка отменена</b>", edited.Text);
        Assert.Contains("Заявитель: Иван", edited.Text);
        Assert.Contains("Просил: +25 мин", edited.Text);
        Assert.Contains("Время отмены: 10:00", edited.Text);
        Assert.Contains("Остаток не изменился:", edited.Text);
        Assert.Null(edited.Keyboard);

        var repeated = context.RequestsService.CancelRequest(request.Id, ChildSid);
        Assert.Equal(ExtraTimeRequestStatus.Cancelled, repeated.Status);
        Assert.Single(context.Client.EditedMessages);
    }

    [Fact]
    public async Task CancelRequest_rejects_other_requester_and_processed_request()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);

        var foreign = Assert.Throws<InvalidOperationException>(
            () => context.RequestsService.CancelRequest(request.Id, "S-1-5-21-other"));
        Assert.Contains("только свою", foreign.Message);
        Assert.Empty(context.Client.EditedMessages);

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(ExtraTimeCallbackData.ForApprove(request.Id), id: "cb-approved"));

        var processed = Assert.Throws<InvalidOperationException>(
            () => context.RequestsService.CancelRequest(request.Id, ChildSid));
        Assert.Contains("обработана", processed.Message);
    }

    [Fact]
    public async Task Message_not_modified_edit_error_is_ignored_for_callback()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        context.Client.EditMessageTextHandler = (_, _, _, _, _) =>
            Task.FromException<TelegramMessage>(
                new TelegramBotApiException(
                    "editMessageText",
                    400,
                    "Bad Request: message is not modified: specified new message content and reply markup are exactly the same"));

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(ExtraTimeCallbackData.ForDeny(request.Id), id: "cb-deny"));

        Assert.Single(context.Client.EditedMessages);
        Assert.Equal("Заявка отклонена.", Assert.Single(context.Client.AnsweredCallbacks).Text);
        Assert.DoesNotContain(
            context.RequestsLogger.Entries,
            entry => entry.Message.Contains("Не удалось обновить сообщение заявки", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unknown_callback_data_gets_short_toast_without_editing()
    {
        using var context = CreateReadyContext();

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback("unknown", id: "cb-unknown"));

        Assert.Empty(context.Client.EditedMessages);
        var answered = Assert.Single(context.Client.AnsweredCallbacks);
        Assert.Equal("cb-unknown", answered.CallbackQueryId);
        Assert.Equal("Действие недоступно.", answered.Text);
    }

    [Fact]
    public async Task Callback_from_foreign_chat_or_old_token_is_ignored()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        var data = ExtraTimeCallbackData.ForApprove(request.Id);

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(data, chatId: ChatId + 1, id: "cb-foreign"));
        await context.RequestsService.HandleCallbackAsync(
            TokenB,
            Callback(data, id: "cb-old-token"));
        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            new TelegramCallbackQuery { Id = "cb-no-message", Data = data });

        Assert.Equal(0, context.RuntimeState.GrantCalls);
        Assert.Empty(context.Client.EditedMessages);
        Assert.Equal(ExtraTimeRequestStatus.Pending,
            context.RequestsService.GetRequestStatus(request.Id)!.Snapshot.Status);
        Assert.Equal(3, context.Client.AnsweredCallbacks.Count);
        Assert.All(
            context.Client.AnsweredCallbacks,
            answer => Assert.Equal("Действие недоступно.", answer.Text));
    }

    [Fact]
    public void Expired_request_is_lazily_expired_on_status_read_and_message_edited_once()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        context.Time.Advance(TimeSpan.FromMinutes(10));

        var status = context.RequestsService.GetRequestStatus(request.Id);

        Assert.NotNull(status);
        Assert.Equal(ExtraTimeRequestStatus.Expired, status!.Snapshot.Status);
        Assert.Equal(context.Time.UtcNow, status.Snapshot.DecidedAtUtc);
        var edited = Assert.Single(context.Client.EditedMessages);
        Assert.Equal(TelegramParseMode.Html, edited.ParseMode);
        Assert.Contains("⌛ <b>Истёк срок</b>", edited.Text);
        Assert.Contains("Заявитель: Иван", edited.Text);
        Assert.Contains("Просил: +15 мин", edited.Text);
        Assert.Contains("Остаток не изменился:", edited.Text);
        Assert.Null(edited.Keyboard);
        Assert.Equal(ExtraTimeRequestStatus.Expired,
            Assert.Single(context.LoadRequests().Requests).Request.Status);

        var again = context.RequestsService.GetRequestStatus(request.Id);
        Assert.Equal(ExtraTimeRequestStatus.Expired, again!.Snapshot.Status);
        Assert.Single(context.Client.EditedMessages);
    }

    [Fact]
    public async Task Callback_for_expired_request_marks_expired_edits_message_and_does_not_grant()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        context.Time.Advance(TimeSpan.FromMinutes(10).Add(TimeSpan.FromSeconds(1)));

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(ExtraTimeCallbackData.ForApprove(request.Id), id: "cb-expired"));

        Assert.Equal(0, context.RuntimeState.GrantCalls);
        var edited = Assert.Single(context.Client.EditedMessages);
        Assert.Contains("⌛ <b>Истёк срок</b>", edited.Text);
        Assert.Contains("Заявитель: Иван", edited.Text);
        Assert.Null(edited.Keyboard);
        Assert.Equal(ExtraTimeRequestStatus.Expired,
            Assert.Single(context.LoadRequests().Requests).Request.Status);
        Assert.Equal("Срок заявки истёк.", Assert.Single(context.Client.AnsweredCallbacks).Text);
    }

    [Fact]
    public async Task ExpirePendingRequests_edits_expired_messages_and_prune_removes_old_requests()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        context.Time.Advance(TimeSpan.FromMinutes(10));

        var expired = await context.RequestsService.ExpirePendingRequestsAsync();

        Assert.Equal(1, expired);
        Assert.Single(context.Client.EditedMessages);
        Assert.Contains("⌛ <b>Истёк срок</b>", context.Client.EditedMessages[0].Text);
        Assert.Contains("Заявитель: Иван", context.Client.EditedMessages[0].Text);
        Assert.Null(context.Client.EditedMessages[0].Keyboard);
        var second = await context.RequestsService.ExpirePendingRequestsAsync();
        Assert.Equal(0, second);
        Assert.Single(context.Client.EditedMessages);
        Assert.Equal(0, context.RequestsService.PruneOldRequests());

        context.Time.Advance(ExtraTimeRequestsData.DefaultRetention + TimeSpan.FromSeconds(1));
        Assert.Equal(1, context.RequestsService.PruneOldRequests());
        Assert.Empty(context.LoadRequests().Requests);
        Assert.Null(context.RequestsService.GetRequestStatus(request.Id));
    }

    [Fact]
    public async Task Parallel_approval_callbacks_grant_time_exactly_once()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 30);
        var data = ExtraTimeCallbackData.ForApprove(request.Id);

        var tasks = Enumerable.Range(0, 12)
            .Select(i => context.RequestsService.HandleCallbackAsync(
                TokenA,
                Callback(data, id: $"cb-parallel-{i}")))
            .ToArray();
        await Task.WhenAll(tasks);

        Assert.Equal(1, context.RuntimeState.GrantCalls);
        Assert.Equal([TimeSpan.FromMinutes(30)], context.RuntimeState.GrantedExtras);
        Assert.Single(context.Client.EditedMessages);
        Assert.Contains("✅ <b>Одобрено</b>: +30 мин", context.Client.EditedMessages[0].Text);
        Assert.Contains("Заявитель: Иван", context.Client.EditedMessages[0].Text);
        Assert.Equal(12, context.Client.AnsweredCallbacks.Count);
        Assert.Equal(ExtraTimeRequestStatus.Approved,
            Assert.Single(context.LoadRequests().Requests).Request.Status);
    }

    [Fact]
    public async Task Parallel_mixed_callbacks_apply_exactly_one_decision()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        var approveData = ExtraTimeCallbackData.ForApprove(request.Id);
        var denyData = ExtraTimeCallbackData.ForDeny(request.Id);

        await Task.WhenAll(
            context.RequestsService.HandleCallbackAsync(
                TokenA,
                Callback(approveData, id: "cb-a")),
            context.RequestsService.HandleCallbackAsync(
                TokenA,
                Callback(denyData, id: "cb-d")));

        var status = Assert.Single(context.LoadRequests().Requests).Request.Status;
        Assert.Contains(status, new[] { ExtraTimeRequestStatus.Approved, ExtraTimeRequestStatus.Denied });
        Assert.Equal(status == ExtraTimeRequestStatus.Approved ? 1 : 0, context.RuntimeState.GrantCalls);
        Assert.Single(context.Client.EditedMessages);
    }

    [Fact]
    public async Task Restart_with_active_request_keeps_pending_and_approval_still_works()
    {
        var storedSettings = LinkedSettings();
        var storedRequests = new ExtraTimeRequestsData();
        var requestId = string.Empty;
        var messageId = 0L;
        DateTimeOffset expiresAt;

        using (var first = CreateReadyContext())
        {
            var request = first.RequestsService.CreateRequest(ChildSid, "Иван", 20);
            requestId = request.Id;
            expiresAt = request.ExpiresAtUtc;
            storedRequests = first.LoadRequests();
            storedSettings = first.LoadSettings();
            messageId = storedRequests.Requests.Single().TelegramMessageId!.Value;
        }

        using var second = new TelegramBotTestContext(
            initialSettings: storedSettings,
            initialRequests: storedRequests);
        second.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");

        var status = second.RequestsService.GetRequestStatus(requestId);
        Assert.NotNull(status);
        Assert.Equal(ExtraTimeRequestStatus.Pending, status!.Snapshot.Status);
        Assert.Equal(expiresAt, status.Snapshot.ExpiresAtUtc);

        await second.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(
                ExtraTimeCallbackData.ForApprove(requestId),
                messageId: messageId,
                id: "cb-restart"));

        Assert.Equal(1, second.RuntimeState.GrantCalls);
        Assert.Equal([TimeSpan.FromMinutes(20)], second.RuntimeState.GrantedExtras);
        Assert.Equal(ExtraTimeRequestStatus.Approved,
            second.RequestsService.GetRequestStatus(requestId)!.Snapshot.Status);
        var edited = Assert.Single(second.Client.EditedMessages);
        Assert.Equal(messageId, edited.MessageId);
        Assert.Contains("✅ <b>Одобрено</b>: +20 мин", edited.Text);
        Assert.Contains("Заявитель: Иван", edited.Text);
        Assert.Contains("Просил: +20 мин", edited.Text);
    }

    [Fact]
    public async Task Quick_approval_uses_selected_minutes_and_preserves_context_in_final_card()
    {
        using var context = CreateReadyContext();
        context.RuntimeState.Status = new TimeGuardStatus(
            new DateOnly(2026, 12, 28),
            TimeSpan.FromHours(3),
            TimeSpan.FromMinutes(90),
            TimeSpan.FromMinutes(90),
            IsExhausted: false,
            ClockRollbackDetected: false,
            new Dictionary<string, long>(),
            DayChanged: false);
        context.RuntimeState.GrantHandler = extra => context.RuntimeState.Status with
        {
            Limit = context.RuntimeState.Status.Limit + extra,
            Bonus = context.RuntimeState.Status.Bonus + extra,
            Remaining = context.RuntimeState.Status.Remaining + extra,
        };
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 25);

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(ExtraTimeCallbackData.ForApprove(request.Id, 15), id: "cb-quick"));

        Assert.Equal(1, context.RuntimeState.GrantCalls);
        Assert.Equal([TimeSpan.FromMinutes(15)], context.RuntimeState.GrantedExtras);
        var edited = Assert.Single(context.Client.EditedMessages);
        Assert.Null(edited.Keyboard);
        Assert.Equal(TelegramParseMode.Html, edited.ParseMode);
        Assert.Contains("✅ <b>Одобрено</b>: +15 мин", edited.Text);
        Assert.Contains("Заявитель: Иван", edited.Text);
        Assert.Contains("Просил: +25 мин", edited.Text);
        Assert.Contains("Решил: Родитель", edited.Text);
        Assert.Contains("Время решения: 10:00", edited.Text);
        Assert.Contains("Остаток после решения: 1 ч 45 мин — это 54% лимита", edited.Text);
        Assert.Contains("Лимит: 3 ч 15 мин · Израсходовано: 1 ч 30 мин", edited.Text);
        var status = context.RequestsService.GetRequestStatus(request.Id);
        Assert.NotNull(status);
        Assert.Equal(ExtraTimeRequestStatus.Approved, status!.Snapshot.Status);
        Assert.Equal(15, status.Snapshot.Minutes);
        Assert.Equal("Одобрено.", Assert.Single(context.Client.AnsweredCallbacks).Text);
    }

    [Fact]
    public async Task Other_callback_prompts_for_custom_minutes_and_next_number_approves_same_card()
    {
        using var context = CreateReadyContext();
        context.RuntimeState.Status = new TimeGuardStatus(
            new DateOnly(2026, 12, 28),
            TimeSpan.FromHours(3),
            TimeSpan.FromMinutes(90),
            TimeSpan.FromMinutes(90),
            IsExhausted: false,
            ClockRollbackDetected: false,
            new Dictionary<string, long>(),
            DayChanged: false);
        context.RuntimeState.GrantHandler = extra => context.RuntimeState.Status with
        {
            Limit = context.RuntimeState.Status.Limit + extra,
            Bonus = context.RuntimeState.Status.Bonus + extra,
            Remaining = context.RuntimeState.Status.Remaining + extra,
        };
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 25);

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(ExtraTimeCallbackData.ForOther(request.Id), id: "cb-other"));

        var prompt = Assert.Single(context.Client.EditedMessages);
        Assert.Equal(1, prompt.MessageId);
        Assert.Contains("Напишите количество минут сообщением в чат", prompt.Text);
        Assert.NotNull(prompt.Keyboard);
        Assert.Equal(
            "Напишите число минут в чат (1–1440).",
            Assert.Single(context.Client.AnsweredCallbacks).Text);

        var invalid = await context.RequestsService.HandleCustomMinutesMessageAsync(
            TokenA,
            new TelegramMessage
            {
                MessageId = 99,
                Chat = new TelegramChat { Id = ChatId },
                From = new TelegramUser { Id = 100, FirstName = "Мама" },
                Text = "abc",
            });
        Assert.False(invalid);
        Assert.Equal(0, context.RuntimeState.GrantCalls);

        var handled = await context.RequestsService.HandleCustomMinutesMessageAsync(
            TokenA,
            new TelegramMessage
            {
                MessageId = 99,
                Chat = new TelegramChat { Id = ChatId },
                From = new TelegramUser { Id = 100, FirstName = "Мама" },
                Text = "45",
            });
        Assert.True(handled);
        Assert.Equal(1, context.RuntimeState.GrantCalls);
        Assert.Equal([TimeSpan.FromMinutes(45)], context.RuntimeState.GrantedExtras);
        Assert.Equal(2, context.Client.EditedMessages.Count);
        var finalCard = context.Client.EditedMessages[1];
        Assert.Equal(1, finalCard.MessageId);
        Assert.Null(finalCard.Keyboard);
        Assert.Contains("✅ <b>Одобрено</b>: +45 мин", finalCard.Text);
        Assert.Contains("Заявитель: Иван", finalCard.Text);
        Assert.Contains("Просил: +25 мин", finalCard.Text);
        Assert.Contains("Решил: Мама", finalCard.Text);
        Assert.Contains("Остаток после решения: 2 ч 15 мин — это 60% лимита", finalCard.Text);
        Assert.Single(context.Client.SentMessages);
        Assert.Equal(45, context.RequestsService.GetRequestStatus(request.Id)!.Snapshot.Minutes);
    }

    [Fact]
    public void Request_message_html_escapes_requester_name_and_uses_configured_reset_hour()
    {
        using var context = CreateReadyContext();
        context.RuntimeState.ResetHour = 6;
        context.RuntimeState.Status = new TimeGuardStatus(
            new DateOnly(2026, 12, 28),
            TimeSpan.FromHours(3),
            TimeSpan.FromMinutes(90),
            TimeSpan.FromMinutes(90),
            IsExhausted: false,
            ClockRollbackDetected: false,
            new Dictionary<string, long>(),
            DayChanged: false);

        context.RequestsService.CreateRequest(ChildSid, "Иван <b>&", 25);

        var sent = Assert.Single(context.Client.SentMessages);
        Assert.Contains("<b>Иван &lt;b&gt;&amp;</b>", sent.Text);
        Assert.DoesNotContain("<b>Иван <b>", sent.Text);
        Assert.Contains("До сброса: 20 ч (в 06:00)", sent.Text);
    }

    [Fact]
    public void Request_message_truncates_long_requester_name_to_telegram_limit()
    {
        using var context = CreateReadyContext();

        context.RequestsService.CreateRequest(ChildSid, new string('И', 5000), 15);

        var sent = Assert.Single(context.Client.SentMessages);
        Assert.True(sent.Text.Length <= TelegramMessageFormatter.MaxTextLength);
        Assert.EndsWith("…</b>", sent.Text);
        Assert.Equal(TelegramParseMode.Html, sent.ParseMode);
    }

    [Fact]
    public async Task Local_grant_cancels_active_request_so_late_approval_cannot_grant_twice()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);

        var cancelled = context.RequestsService.CancelActiveRequestsForLocalGrant();

        Assert.Equal(1, cancelled);
        Assert.Equal(0, context.RequestsService.CancelActiveRequestsForLocalGrant());
        Assert.Equal(ExtraTimeRequestStatus.Cancelled,
            Assert.Single(context.LoadRequests().Requests).Request.Status);

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(ExtraTimeCallbackData.ForApprove(request.Id), id: "cb-after-local"));

        Assert.Equal(0, context.RuntimeState.GrantCalls);
        Assert.Empty(context.Client.EditedMessages);
        Assert.Equal("Заявка отменена.", Assert.Single(context.Client.AnsweredCallbacks).Text);
    }

    [Fact]
    public void Send_failure_cancels_unposted_request_logs_without_token_and_allows_retry()
    {
        using var context = CreateReadyContext();
        context.Client.SendMessageHandler = (_, _, _, _) =>
            Task.FromException<TelegramMessage>(
                new IOException($"Сеть недоступна {TokenA}"));

        var exception = Assert.Throws<IOException>(
            () => context.RequestsService.CreateRequest(ChildSid, "Иван", 15));

        Assert.NotNull(exception);
        var failed = Assert.Single(context.LoadRequests().Requests);
        Assert.Equal(ExtraTimeRequestStatus.Cancelled, failed.Request.Status);
        Assert.All(
            context.RequestsLogger.Entries,
            entry => Assert.DoesNotContain(TokenA, entry.Message));

        context.Client.SendMessageHandler = null;
        var retry = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        Assert.Equal(ExtraTimeRequestStatus.Pending, retry.Status);
        Assert.NotEqual(failed.Request.Id, retry.Id);
    }

    [Fact]
    public async Task Grant_failure_reverts_claim_to_pending_and_does_not_edit_message()
    {
        using var context = CreateReadyContext();
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        context.RuntimeState.GrantHandler = _ => throw new IOException("диск недоступен");

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            Callback(ExtraTimeCallbackData.ForApprove(request.Id), id: "cb-fail"));

        Assert.Single(context.RuntimeState.GrantedExtras);
        Assert.Empty(context.Client.EditedMessages);
        var stored = Assert.Single(context.LoadRequests().Requests).Request;
        Assert.Equal(ExtraTimeRequestStatus.Pending, stored.Status);
        Assert.Null(stored.DecidedAtUtc);
        Assert.Equal("Не удалось начислить время.", Assert.Single(context.Client.AnsweredCallbacks).Text);
    }
}
