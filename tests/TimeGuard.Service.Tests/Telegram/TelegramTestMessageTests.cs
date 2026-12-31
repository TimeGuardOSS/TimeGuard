using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc.Commands;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Tests.Ipc;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramTestMessageTests
{
    private const string TokenA = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const long ChatId = 987654321;

    private static TelegramSettings LinkedSettings() => new()
    {
        Token = TokenA,
        BotUsername = "TimeGuardTestBot",
        ChatId = ChatId,
        ChatTitle = "Родитель",
    };

    private static TelegramTestMessageService CreateService(TelegramBotTestContext context) =>
        new(
            context.Service,
            context.Client,
            NullLogger<TelegramTestMessageService>.Instance);

    [Fact]
    public void Test_message_sends_html_message_to_linked_chat_and_returns_snapshot()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");
        var handler = new SendTelegramTestMessageCommandHandler(
            CreateService(context),
            context.Service);

        var response = handler.Handle(
            new SendTelegramTestMessageRequest { Pin = "4826" },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.NotNull(response.TelegramSettings);
        Assert.Equal(typeof(SendTelegramTestMessageRequest), handler.RequestType);
        var message = Assert.Single(context.Client.SentMessages);
        Assert.Equal(TokenA, message.Token);
        Assert.Equal(ChatId, message.ChatId);
        Assert.Equal(TelegramParseMode.Html, message.ParseMode);
        Assert.Contains("TimeGuard на связи", message.Text);
        Assert.Contains("тестовое сообщение", message.Text);
        Assert.DoesNotContain(TokenA, message.Text);
    }

    [Fact]
    public void Test_message_requires_ready_bot_and_linked_chat()
    {
        using var context = new TelegramBotTestContext();
        var handler = new SendTelegramTestMessageCommandHandler(
            CreateService(context),
            context.Service);

        var notConfigured = handler.Handle(
            new SendTelegramTestMessageRequest(),
            FakeClientIdentityProvider.Admin);
        Assert.False(notConfigured.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, notConfigured.ErrorCode);
        Assert.Contains("привязки", notConfigured.ErrorMessage);
        Assert.Empty(context.Client.SentMessages);

        context.Service.SetToken(TokenA);
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");
        var notLinked = handler.Handle(
            new SendTelegramTestMessageRequest(),
            FakeClientIdentityProvider.Admin);
        Assert.False(notLinked.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, notLinked.ErrorCode);
        Assert.Empty(context.Client.SentMessages);
    }

    [Fact]
    public void Test_message_api_error_is_returned_without_token()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");
        context.Client.SendMessageHandler = (_, _, _, _) =>
            Task.FromException<TelegramMessage>(
                new TelegramBotApiException("sendMessage", 400, $"Bad token {TokenA}"));
        var handler = new SendTelegramTestMessageCommandHandler(
            CreateService(context),
            context.Service);

        var response = handler.Handle(
            new SendTelegramTestMessageRequest(),
            FakeClientIdentityProvider.Admin);

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.TelegramUnavailable, response.ErrorCode);
        Assert.NotNull(response.ErrorMessage);
        Assert.DoesNotContain(TokenA, response.ErrorMessage);
        Assert.Contains("***", response.ErrorMessage);
    }
}
