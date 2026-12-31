using TimeGuard.Core;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class ExtraTimeRequestWorkerTests
{
    private const string TokenA = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const long ChatId = 987654321;
    private const string ChildSid = "S-1-5-21-1000-2000-3000-1001";

    [Fact]
    public async Task Cleanup_worker_expires_pending_request_and_edits_message_on_interval()
    {
        var options = new TelegramOptions { CleanupInterval = TimeSpan.FromSeconds(5) };
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings
            {
                Token = TokenA,
                BotUsername = "TimeGuardTestBot",
                ChatId = ChatId,
                ChatTitle = "Родитель",
            },
            options: options);
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");
        var request = context.RequestsService.CreateRequest(ChildSid, "Иван", 15);
        var worker = context.CreateCleanupWorker();

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await context.WaitUntilAsync(
                () => context.Time.ScheduledDelays.Contains(options.CleanupInterval),
                "планирование таймера фоновой очистки");

            context.Time.Advance(TimeSpan.FromMinutes(10));

            await context.WaitUntilAsync(
                () => context.Client.EditedMessages.Count == 1,
                "редактирование истёкшей заявки фоновым worker-ом");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        var status = context.RequestsService.GetRequestStatus(request.Id);
        Assert.NotNull(status);
        Assert.Equal(ExtraTimeRequestStatus.Expired, status!.Snapshot.Status);
        var edited = Assert.Single(context.Client.EditedMessages);
        Assert.Contains("⌛ <b>Истёк срок</b>", edited.Text);
        Assert.Contains("Заявитель: Иван", edited.Text);
        Assert.Null(edited.Keyboard);
        Assert.Equal(TelegramParseMode.Html, edited.ParseMode);
    }
}
