using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramMultiChatTests
{
    private const string TokenA = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const long ParentChatId = 555;
    private const long ObserverChatId = 666;
    private const string ChildSid = "S-1-5-21-1000-2000-3000-1001";

    private sealed class NoForbiddenLaunchSource : IForbiddenLaunchSource
    {
        public IReadOnlyList<ForbiddenLaunchAttempt> DrainForbiddenLaunchAttempts() => [];
    }

    private static TelegramSettings MultiChatSettings()
    {
        var settings = new TelegramSettings
        {
            Token = TokenA,
            BotUsername = "TimeGuardTestBot",
            ChatId = ParentChatId,
            ChatTitle = "Родитель",
            AdditionalChats =
            [
                new TelegramLinkedChat
                {
                    LinkId = "obs-1",
                    ChatId = ObserverChatId,
                    ChatTitle = "Бабушка",
                    Role = TelegramChatRole.Observer,
                },
            ],
        };
        settings.Validate();
        return settings;
    }

    private static TelegramBotTestContext CreateReadyContext()
    {
        var context = new TelegramBotTestContext(initialSettings: MultiChatSettings());
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");
        return context;
    }

    private static TelegramCallbackQuery Callback(
        string data,
        long chatId,
        long messageId,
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
    public void Service_links_additional_observer_and_parent_chats_with_roles()
    {
        using var context = new TelegramBotTestContext();
        context.Service.SetToken(TokenA);
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");

        var observerCode = context.Service.CreatePairingCode(TelegramChatRole.Observer).PairingCode!;
        Assert.Equal(TelegramChatRole.Observer, context.Service.GetSnapshot().PairingCodeRole);

        Assert.Equal(
            TelegramPairingOutcome.Linked,
            context.Service.TryLinkChat(observerCode, ObserverChatId, "Бабушка"));
        var primaryCode = context.Service.CreatePairingCode(TelegramChatRole.Parent).PairingCode!;
        Assert.Equal(
            TelegramPairingOutcome.Linked,
            context.Service.TryLinkChat(primaryCode, ParentChatId, "Родитель"));

        var stored = context.LoadSettings();
        Assert.Equal(ParentChatId, stored.ChatId);
        var observer = Assert.Single(stored.AdditionalChats);
        Assert.Equal(ObserverChatId, observer.ChatId);
        Assert.Equal(TelegramChatRole.Observer, observer.Role);
        Assert.Equal("Бабушка", observer.ChatTitle);

        var snapshot = context.Service.GetSnapshot();
        Assert.True(snapshot.IsChatLinked);
        Assert.Equal(2, snapshot.LinkedChats.Count);
        Assert.Contains(snapshot.LinkedChats, chat =>
            chat.Role == TelegramChatRole.Parent && chat.Title == "Родитель");
        Assert.Contains(snapshot.LinkedChats, chat =>
            chat.Role == TelegramChatRole.Observer && chat.Title == "Бабушка");
        Assert.DoesNotContain("666", System.Text.Json.JsonSerializer.Serialize(snapshot));

        Assert.True(context.Service.IsLinkedChatForToken(TokenA, ObserverChatId));
        Assert.True(context.Service.IsParentChatForToken(TokenA, ParentChatId));
        Assert.False(context.Service.IsParentChatForToken(TokenA, ObserverChatId));
        Assert.Single(context.Service.GetApprovalTargets());
        Assert.Equal(2, context.Service.GetNotificationTargets().Count);
    }

    [Fact]
    public void Service_rejects_linking_beyond_limit_and_unlinks_only_selected_chat()
    {
        var settings = MultiChatSettings();
        settings.AdditionalChats.Add(new TelegramLinkedChat
        {
            LinkId = "par-2",
            ChatId = 777,
            ChatTitle = "Второй родитель",
            Role = TelegramChatRole.Parent,
        });
        settings.AdditionalChats.Add(new TelegramLinkedChat
        {
            LinkId = "obs-2",
            ChatId = 888,
            ChatTitle = "Дедушка",
            Role = TelegramChatRole.Observer,
        });
        using var context = new TelegramBotTestContext(initialSettings: settings);
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");

        Assert.Throws<InvalidOperationException>(() =>
            context.Service.CreatePairingCode(TelegramChatRole.Parent));
        Assert.Equal(2, context.Service.GetApprovalTargets().Count);

        context.Service.UnlinkChat("obs-1");
        var stored = context.LoadSettings();
        Assert.Equal(ParentChatId, stored.ChatId);
        Assert.Equal(2, stored.AdditionalChats.Count);
        Assert.DoesNotContain(stored.AdditionalChats, chat => chat.LinkId == "obs-1");
        Assert.Contains(stored.AdditionalChats, chat => chat.LinkId == "par-2");

        context.Service.UnlinkChat("primary");
        stored = context.LoadSettings();
        Assert.Null(stored.ChatId);
        Assert.Equal(2, stored.AdditionalChats.Count);

        context.Service.UnlinkChat();
        Assert.False(context.LoadSettings().HasLinkedChat);
    }

    [Fact]
    public void Observer_can_read_status_but_cannot_run_control_commands()
    {
        using var context = CreateReadyContext();

        var status = context.CommandService.TryBuildReply(TokenA, ObserverChatId, "/status");
        Assert.NotNull(status);

        var bonus = context.CommandService.TryBuildReply(TokenA, ObserverChatId, "/bonus")!;
        Assert.Contains("только родительский чат", bonus.Text);
        var pause = context.CommandService.TryBuildReply(TokenA, ObserverChatId, "/pause 3")!;
        Assert.Contains("только родительский чат", pause.Text);
        Assert.Equal(0, context.RuntimeState.GrantBonusDayCalls);
        Assert.Empty(context.RuntimeState.ControlPauses);

        var parentBonus = context.CommandService.TryBuildReply(TokenA, ParentChatId, "/bonus")!;
        Assert.Contains("Безлимит на сегодня включён", parentBonus.Text);
        Assert.Equal(1, context.RuntimeState.GrantBonusDayCalls);

        var parentPause = context.CommandService.TryBuildReply(TokenA, ParentChatId, "/pause 3")!;
        Assert.Contains("приостановлен на 3 ч", parentPause.Text);
        Assert.Equal([TimeSpan.FromHours(3)], context.RuntimeState.ControlPauses);

        var invalid = context.CommandService.TryBuildReply(TokenA, ParentChatId, "/pause 100")!;
        Assert.Contains("от 1 до 72", invalid.Text);

        var resume = context.CommandService.TryBuildReply(TokenA, ParentChatId, "/resume")!;
        Assert.Contains("снято", resume.Text);
        Assert.Equal(1, context.RuntimeState.CancelControlOverrideCalls);

        var pauseOff = context.CommandService.TryBuildReply(TokenA, ParentChatId, "/pause off")!;
        Assert.Contains("не активна", pauseOff.Text);
    }

    [Fact]
    public async Task Extra_time_request_goes_to_parent_with_buttons_and_observer_read_only()
    {
        using var context = CreateReadyContext();

        var snapshot = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);

        var sent = context.Client.SentMessages;
        Assert.Equal(2, sent.Count);
        var toParent = Assert.Single(sent, message => message.ChatId == ParentChatId);
        var toObserver = Assert.Single(sent, message => message.ChatId == ObserverChatId);
        Assert.NotNull(toParent.Keyboard);
        Assert.Null(toObserver.Keyboard);
        Assert.Contains("<b>Иван</b>", toObserver.Text);

        var stored = Assert.Single(context.LoadRequests().Requests);
        Assert.Equal(2, stored.TelegramMessages.Count);

        var observerCallback = Callback(
            ExtraTimeCallbackData.ForApprove(snapshot.Id, 15),
            ObserverChatId,
            messageId: 2,
            id: "cb-observer");
        await context.RequestsService.HandleCallbackAsync(TokenA, observerCallback);
        Assert.Equal(
            ExtraTimeRequestStatus.Pending,
            context.Registry.Get(snapshot.Id)!.Request.Status);
        Assert.Contains(
            context.Client.AnsweredCallbacks,
            call => call.Text == "Действие недоступно.");

        var parentCallback = Callback(
            ExtraTimeCallbackData.ForApprove(snapshot.Id, 15),
            ParentChatId,
            messageId: 1,
            id: "cb-parent");
        await context.RequestsService.HandleCallbackAsync(TokenA, parentCallback);

        Assert.Equal(
            ExtraTimeRequestStatus.Approved,
            context.Registry.Get(snapshot.Id)!.Request.Status);
        Assert.Contains(
            context.Client.EditedMessages,
            edit => edit.ChatId == ParentChatId && edit.Text.Contains("Одобрено"));
        Assert.Contains(
            context.Client.EditedMessages,
            edit => edit.ChatId == ObserverChatId && edit.Text.Contains("Одобрено"));
    }

    [Fact]
    public async Task Notifications_and_test_message_are_sent_to_all_linked_chats()
    {
        using var context = CreateReadyContext();
        context.RuntimeState.Status = new TimeGuardStatus(
            new DateOnly(2026, 12, 28),
            TimeSpan.FromHours(3),
            TimeSpan.FromMinutes(171),
            TimeSpan.FromMinutes(9),
            IsExhausted: false,
            ClockRollbackDetected: false,
            new Dictionary<string, long>(),
            DayChanged: false);
        var store = new TelegramNotificationStateStore(context.Paths);
        var notifications = new TelegramNotificationService(
            context.Service,
            context.RuntimeState,
            context.Client,
            new NoForbiddenLaunchSource(),
            store,
            context.Time,
            NullLogger<TelegramNotificationService>.Instance);
        notifications.Initialize(store.LoadOrCreate().Value);

        await notifications.ProcessAsync();

        Assert.Contains(context.Client.SentMessages, message => message.ChatId == ParentChatId);
        Assert.Contains(context.Client.SentMessages, message => message.ChatId == ObserverChatId);
        var beforeTestMessage = context.Client.SentMessages.Count;

        var testMessages = new TelegramTestMessageService(
            context.Service,
            context.Client,
            NullLogger<TelegramTestMessageService>.Instance);
        await testMessages.SendAsync();

        Assert.Equal(
            [ParentChatId, ObserverChatId],
            context.Client.SentMessages
                .Skip(beforeTestMessage)
                .Select(message => message.ChatId)
                .Order()
                .ToArray());
    }
}
