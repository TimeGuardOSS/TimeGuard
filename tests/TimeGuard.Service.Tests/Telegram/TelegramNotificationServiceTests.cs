using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Core;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramNotificationServiceTests
{
    private const string TokenA = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const long ChatId = 987654321;

    private sealed class FakeForbiddenLaunchSource : IForbiddenLaunchSource
    {
        private readonly List<ForbiddenLaunchAttempt> _attempts = [];

        public void Add(string path, int processId = 100)
        {
            _attempts.Add(new ForbiddenLaunchAttempt(
                path,
                1,
                processId,
                new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero)));
        }

        public IReadOnlyList<ForbiddenLaunchAttempt> DrainForbiddenLaunchAttempts()
        {
            var result = _attempts.ToArray();
            _attempts.Clear();
            return result;
        }
    }

    private static TimeGuardStatus Status(
        int remainingMinutes = 90,
        int limitMinutes = 180,
        bool exhausted = false,
        string logicalDay = "2026-12-28",
        Dictionary<string, long>? spentByAppMs = null) =>
        new(
            DateOnly.Parse(logicalDay, System.Globalization.CultureInfo.InvariantCulture),
            TimeSpan.FromMinutes(limitMinutes),
            TimeSpan.FromMinutes(exhausted ? limitMinutes : limitMinutes - remainingMinutes),
            TimeSpan.FromMinutes(exhausted ? 0 : remainingMinutes),
            exhausted,
            ClockRollbackDetected: false,
            spentByAppMs ?? new Dictionary<string, long>(),
            DayChanged: false);

    private static (TelegramBotTestContext Context,
        TelegramNotificationService Service,
        TelegramNotificationStateStore Store,
        FakeForbiddenLaunchSource Forbidden) Create(
        Action<TelegramSettings>? configure = null)
    {
        var settings = new TelegramSettings
        {
            Token = TokenA,
            BotUsername = "TimeGuardTestBot",
            ChatId = ChatId,
            ChatTitle = "Родитель",
        };
        configure?.Invoke(settings);
        settings.Validate();
        var context = new TelegramBotTestContext(initialSettings: settings);
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");
        var store = new TelegramNotificationStateStore(context.Paths);
        var forbidden = new FakeForbiddenLaunchSource();
        var service = new TelegramNotificationService(
            context.Service,
            context.RuntimeState,
            context.Client,
            forbidden,
            store,
            context.Time,
            NullLogger<TelegramNotificationService>.Instance);
        service.Initialize(store.LoadOrCreate().Value);
        return (context, service, store, forbidden);
    }

    [Fact]
    public async Task Threshold_notifications_are_sent_once_per_day_and_survive_restart()
    {
        var (context, service, store, _) = Create();
        using var scope = context;

        context.RuntimeState.Status = Status(remainingMinutes: 11);
        await service.ProcessAsync();
        Assert.Empty(context.Client.SentMessages);

        context.RuntimeState.Status = Status(remainingMinutes: 9);
        await service.ProcessAsync();
        var first = Assert.Single(context.Client.SentMessages);
        Assert.Equal(ChatId, first.ChatId);
        Assert.Equal(TelegramParseMode.Html, first.ParseMode);
        Assert.Contains("Осталось", first.Text);
        Assert.Contains("9 мин", first.Text);
        Assert.Contains("порог 10 мин", first.Text);
        Assert.Contains(store.LoadOrCreate().Value.SentThresholdMinutes, threshold => threshold == 10);

        await service.ProcessAsync();
        Assert.Single(context.Client.SentMessages);

        var restartedStore = new TelegramNotificationStateStore(context.Paths);
        var restarted = new TelegramNotificationService(
            context.Service,
            context.RuntimeState,
            context.Client,
            new FakeForbiddenLaunchSource(),
            restartedStore,
            context.Time,
            NullLogger<TelegramNotificationService>.Instance);
        restarted.Initialize(restartedStore.LoadOrCreate().Value);
        await restarted.ProcessAsync();
        Assert.Single(context.Client.SentMessages);

        context.RuntimeState.Status = Status(remainingMinutes: 4);
        await restarted.ProcessAsync();
        Assert.Equal(2, context.Client.SentMessages.Count);
        Assert.Contains("порог 5 мин", context.Client.SentMessages[1].Text);

        context.RuntimeState.Status = Status(remainingMinutes: 0, exhausted: false);
        context.RuntimeState.Status = context.RuntimeState.Status with
        {
            Remaining = TimeSpan.FromSeconds(30),
            Spent = TimeSpan.FromMinutes(179.5),
        };
        await restarted.ProcessAsync();
        Assert.Equal(3, context.Client.SentMessages.Count);
        Assert.Contains("порог 1 мин", context.Client.SentMessages[2].Text);

        context.RuntimeState.Status = Status(remainingMinutes: 9, logicalDay: "2026-12-29");
        await restarted.ProcessAsync();
        Assert.Equal(4, context.Client.SentMessages.Count);
        var state = restartedStore.LoadOrCreate().Value;
        Assert.Equal("2026-12-29", state.LogicalDay);
        Assert.Equal([10], state.SentThresholdMinutes);
    }

    [Fact]
    public async Task Exhausted_notification_is_deduplicated_and_resets_next_day()
    {
        var (context, service, store, _) = Create();
        using var scope = context;
        context.RuntimeState.Status = Status(exhausted: true);

        await service.ProcessAsync();
        var sent = Assert.Single(context.Client.SentMessages);
        Assert.Contains("Лимит исчерпан", sent.Text);
        Assert.Contains("Учитываемые приложения закрыты", sent.Text);
        Assert.True(store.LoadOrCreate().Value.LimitExhaustedSent);

        await service.ProcessAsync();
        Assert.Single(context.Client.SentMessages);

        context.RuntimeState.Status = Status(exhausted: true, logicalDay: "2026-12-29");
        await service.ProcessAsync();
        Assert.Equal(2, context.Client.SentMessages.Count);
        Assert.Equal("2026-12-29", store.LoadOrCreate().Value.LogicalDay);
        Assert.True(store.LoadOrCreate().Value.LimitExhaustedSent);
    }

    [Fact]
    public async Task Daily_summary_respects_configured_time_and_deduplicates_per_day()
    {
        var (context, service, store, _) = Create(settings =>
        {
            settings.NotifyDailySummary = true;
            settings.DailySummaryHour = 21;
            settings.DailySummaryMinute = 0;
        });
        using var scope = context;
        context.RuntimeState.Status = Status(
            remainingMinutes: 90,
            logicalDay: "2026-12-28",
            spentByAppMs: new Dictionary<string, long> { [@"C:\Games\game.exe"] = 60 * 60_000L });
        context.Time.UtcNow = new DateTimeOffset(2026, 12, 28, 20, 59, 0, TimeSpan.Zero);

        await service.ProcessAsync();
        Assert.Empty(context.Client.SentMessages);

        context.Time.UtcNow = new DateTimeOffset(2026, 12, 28, 21, 0, 0, TimeSpan.Zero);
        await service.ProcessAsync();
        var summary = Assert.Single(context.Client.SentMessages);
        Assert.Contains("Итоги дня за 2026-12-28", summary.Text);
        Assert.Contains("Топ приложений", summary.Text);
        Assert.Contains("game.exe", summary.Text);
        Assert.True(store.LoadOrCreate().Value.DailySummarySent);

        await service.ProcessAsync();
        Assert.Single(context.Client.SentMessages);

        context.RuntimeState.Status = Status(logicalDay: "2026-12-29", remainingMinutes: 90);
        context.Time.UtcNow = new DateTimeOffset(2026, 12, 29, 21, 0, 0, TimeSpan.Zero);
        await service.ProcessAsync();
        Assert.Equal(2, context.Client.SentMessages.Count);
        Assert.Equal("2026-12-29", store.LoadOrCreate().Value.LogicalDay);
    }

    [Fact]
    public async Task Forbidden_launch_notification_is_optional_and_deduplicated_per_path_and_day()
    {
        var (context, service, store, forbidden) = Create(settings =>
        {
            settings.NotifyForbiddenLaunch = false;
            settings.NotifyThresholds = false;
            settings.NotifyLimitExhausted = false;
            settings.NotifyDailySummary = false;
        });
        using var scope = context;
        context.RuntimeState.Status = Status();

        forbidden.Add(@"C:\Games\forbidden.exe");
        await service.ProcessAsync();
        Assert.Empty(context.Client.SentMessages);

        context.Service.UpdateNotificationSettings(
            context.Service.GetNotificationSettings() with { NotifyForbiddenLaunch = true });
        forbidden.Add(@"C:\Games\forbidden.exe", processId: 101);
        await service.ProcessAsync();
        var first = Assert.Single(context.Client.SentMessages);
        Assert.Contains("Попытка запуска запрещённого приложения", first.Text);
        Assert.Contains("forbidden.exe", first.Text);
        Assert.Contains(@"C:\Games\forbidden.exe", store.LoadOrCreate().Value.SentForbiddenPaths);

        forbidden.Add(@"C:\Games\forbidden.exe", processId: 102);
        await service.ProcessAsync();
        Assert.Single(context.Client.SentMessages);

        forbidden.Add(@"C:\Games\other & bad.exe", processId: 103);
        await service.ProcessAsync();
        Assert.Equal(2, context.Client.SentMessages.Count);
        Assert.Contains("other &amp; bad.exe", context.Client.SentMessages[1].Text);

        context.RuntimeState.Status = Status(logicalDay: "2026-12-29");
        forbidden.Add(@"C:\Games\forbidden.exe", processId: 104);
        await service.ProcessAsync();
        Assert.Equal(3, context.Client.SentMessages.Count);
    }

    [Fact]
    public async Task Disabled_notifications_do_not_send_threshold_or_exhausted_messages()
    {
        var (context, service, _, _) = Create(settings =>
        {
            settings.NotifyThresholds = false;
            settings.NotifyLimitExhausted = false;
            settings.NotifyDailySummary = false;
        });
        using var scope = context;

        context.RuntimeState.Status = Status(remainingMinutes: 1);
        await service.ProcessAsync();
        context.RuntimeState.Status = Status(exhausted: true);
        await service.ProcessAsync();
        context.Time.UtcNow = new DateTimeOffset(2026, 12, 28, 23, 0, 0, TimeSpan.Zero);
        await service.ProcessAsync();

        Assert.Empty(context.Client.SentMessages);
    }
}
