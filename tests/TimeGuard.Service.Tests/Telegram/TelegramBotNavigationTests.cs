using TimeGuard.Core;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramBotNavigationTests
{
    private const string TokenA = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const long ChatId = 555;
    private const long MessageId = 77;

    private static TelegramSettings LinkedSettings() => new()
    {
        Token = TokenA,
        BotUsername = "TimeGuardTestBot",
        ChatId = ChatId,
        ChatTitle = "Родитель",
    };

    private sealed class FixedObservedApplications : IObservedApplicationStore
    {
        public List<ObservedApplication> Items { get; } = [];

        public void Observe(
            MonitoringSnapshot snapshot,
            string systemRoot,
            DateTimeOffset observedAt,
            ProcessStatusResolver? resolver = null)
        {
        }

        public IReadOnlyList<ObservedApplication> GetSnapshot() => Items;
    }

    [Fact]
    public void Application_views_exclude_inherited_helpers()
    {
        var observed = new FixedObservedApplications();
        observed.Items.Add(new ObservedApplication(
            @"C:\APPS\BROWSER.EXE",
            null,
            IsRunning: true,
            new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero),
            InheritedFromPath: @"C:\TOOLS\OPENCODE\OPENCODE.EXE"));
        using var context = new TelegramBotTestContext(
            initialSettings: LinkedSettings(),
            observedApplications: observed);
        context.RuntimeState.Status = SampleStatus();
        context.RuntimeState.StatisticsHandler = SampleStatistics;

        var today = context.CommandService.TryBuildReply(TokenA, ChatId, "/today");
        var week = context.CommandService.TryBuildReply(TokenA, ChatId, "/week");
        var apps = context.CommandService.TryBuildReply(TokenA, ChatId, "/apps");

        Assert.NotNull(today);
        Assert.NotNull(week);
        Assert.NotNull(apps);
        Assert.DoesNotContain("browser.exe", today.Text);
        Assert.Contains("game.exe", today.Text);
        Assert.DoesNotContain("browser.exe", week.Text);
        Assert.DoesNotContain("browser.exe", apps.Text);
        Assert.Contains("game.exe", apps.Text);
    }

    private static TimeGuardStatus SampleStatus() => new(
        LogicalDay: new DateOnly(2026, 12, 28),
        Limit: TimeSpan.FromHours(3),
        Spent: TimeSpan.FromMinutes(90),
        Remaining: TimeSpan.FromMinutes(90),
        IsExhausted: false,
        ClockRollbackDetected: false,
        SpentByAppMs: new Dictionary<string, long>
        {
            [@"C:\Games\game.exe"] = 60 * 60_000L,
            [@"C:\Apps\browser.exe"] = 30 * 60_000L,
        },
        DayChanged: false);

    private static UsageStatistics SampleStatistics(int days)
    {
        var today = new DateOnly(2026, 12, 28);
        var summaries = new List<UsageDaySummary>(days);
        for (var index = 0; index < days; index++)
        {
            var day = today.AddDays(index - days + 1);
            var isToday = index == days - 1;
            const long limitMs = 3 * 60 * 60_000L;
            var spentMs = isToday ? 90 * 60_000L : 30 * 60_000L;
            var remainingMs = Math.Max(0, limitMs - spentMs);
            summaries.Add(new UsageDaySummary(
                day,
                limitMs,
                spentMs,
                remainingMs,
                remainingMs <= 0,
                isToday,
                new Dictionary<string, long>
                {
                    [@"C:\Games\game.exe"] = isToday ? 60 * 60_000L : 30 * 60_000L,
                    [@"C:\Apps\browser.exe"] = isToday ? 30 * 60_000L : 0,
                }));
        }

        return new UsageStatistics(summaries);
    }

    private static TelegramUpdate CallbackUpdate(
        long updateId,
        long chatId,
        long messageId,
        string id,
        string? data,
        bool includeMessage = true,
        bool withPhoto = false) =>
        new()
        {
            UpdateId = updateId,
            CallbackQuery = new TelegramCallbackQuery
            {
                Id = id,
                Data = data,
                From = new TelegramUser { Id = 100, IsBot = false, FirstName = "Родитель" },
                Message = includeMessage
                    ? new TelegramMessage
                    {
                        MessageId = messageId,
                        Chat = new TelegramChat { Id = chatId, Type = "private" },
                        Photo = withPhoto ? [new TelegramPhotoSize { FileId = "photo-1" }] : null,
                    }
                    : null,
            },
        };

    private static void AssertNavigationKeyboard(
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? keyboard,
        TelegramBotView currentView)
    {
        Assert.NotNull(keyboard);
        var buttons = keyboard!.SelectMany(row => row).ToArray();
        Assert.Equal(
            ["Обновить", "Сегодня", "Неделя", "Приложения"],
            buttons.Select(button => button.Text).ToArray());
        Assert.Equal(
            [
                TelegramBotCallbackData.ForView(currentView),
                TelegramBotCallbackData.ForView(TelegramBotView.Today),
                TelegramBotCallbackData.ForView(TelegramBotView.Week),
                TelegramBotCallbackData.ForView(TelegramBotView.Applications),
            ],
            buttons.Select(button => button.CallbackData).ToArray());
    }

    [Fact]
    public void Status_and_today_replies_include_navigation_keyboard_and_all_views_build()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());
        Assert.True(context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot"));
        context.RuntimeState.Status = SampleStatus();
        context.RuntimeState.StatisticsHandler = SampleStatistics;

        var status = context.CommandService.TryBuildReply(TokenA, ChatId, "/status");
        Assert.NotNull(status);
        AssertNavigationKeyboard(status.InlineKeyboard, TelegramBotView.Status);

        var today = context.CommandService.TryBuildReply(TokenA, ChatId, "/today");
        Assert.NotNull(today);
        AssertNavigationKeyboard(today.InlineKeyboard, TelegramBotView.Today);

        var help = context.CommandService.TryBuildReply(TokenA, ChatId, "/help");
        Assert.NotNull(help);
        Assert.Null(help.InlineKeyboard);
        Assert.Contains("/week", help.Text);
        Assert.Contains("/limits", help.Text);
        Assert.Contains("/apps", help.Text);

        var weekCommand = context.CommandService.TryBuildReply(TokenA, ChatId, "/week");
        Assert.NotNull(weekCommand);
        Assert.Contains("Сводка за неделю", weekCommand.Text);
        Assert.NotNull(weekCommand.ChartPng);
        Assert.Equal("timeguard-week.png", weekCommand.ChartFileName);
        AssertNavigationKeyboard(weekCommand.InlineKeyboard, TelegramBotView.Week);

        var week = context.CommandService.TryBuildCallbackReply(TokenA, ChatId, TelegramBotView.Week);
        Assert.NotNull(week);
        Assert.Contains("Сводка за неделю", week.Text);
        Assert.Contains("2026-12-22 — 2026-12-28", week.Text);
        Assert.Contains("Израсходовано: 4 ч 30 мин", week.Text);
        Assert.Contains("Лимит за неделю: 21 ч", week.Text);
        Assert.Contains("Использовано от лимита: 21%", week.Text);
        Assert.Contains("В среднем за день: 39 мин", week.Text);
        Assert.Contains("28.12 (сегодня): 1 ч 30 мин из 3 ч · осталось 50% ▓▓▓░░░", week.Text);
        Assert.Contains("Топ приложений за неделю:", week.Text);
        Assert.Contains("1. game.exe — 4 ч · 89%", week.Text);
        Assert.Contains("2. browser.exe — 30 мин · 11%", week.Text);
        AssertNavigationKeyboard(week.InlineKeyboard, TelegramBotView.Week);

        var appsCommand = context.CommandService.TryBuildReply(TokenA, ChatId, "/apps");
        Assert.NotNull(appsCommand);
        Assert.Contains("Приложения за 7 дней", appsCommand.Text);
        Assert.Contains("1. game.exe — 4 ч · 89%", appsCommand.Text);
        Assert.Contains("2. browser.exe — 30 мин · 11%", appsCommand.Text);
        Assert.NotNull(appsCommand.ChartPng);
        Assert.Equal("timeguard-applications.png", appsCommand.ChartFileName);
        AssertNavigationKeyboard(appsCommand.InlineKeyboard, TelegramBotView.Applications);

        context.RuntimeState.Settings = TimeGuardSettings.CreateDefault();
        context.RuntimeState.Settings.SetLimit(DayOfWeek.Monday, 120);
        context.RuntimeState.Settings.SetLimit(DayOfWeek.Tuesday, 0);
        context.RuntimeState.Settings.ResetHour = 6;
        var limitsCommand = context.CommandService.TryBuildReply(TokenA, ChatId, "/limits");
        Assert.NotNull(limitsCommand);
        Assert.Null(limitsCommand.ChartPng);
        Assert.Null(limitsCommand.InlineKeyboard);
        Assert.Contains("Лимиты TimeGuard", limitsCommand.Text);
        Assert.Contains("Понедельник: 2 ч", limitsCommand.Text);
        Assert.Contains("Вторник: 0 мин", limitsCommand.Text);
        Assert.Contains("Воскресенье: 3 ч", limitsCommand.Text);
        Assert.Contains("Час сброса: 06:00", limitsCommand.Text);
        Assert.Contains("До сброса: 20 ч", limitsCommand.Text);
        Assert.Contains("При текущем темпе остаток закончится примерно в 16:00", status.Text);
        Assert.Contains("Сегодня на 60 мин больше, чем в среднем (30 мин)", status.Text);
        Assert.Contains("При текущем темпе остаток закончится примерно в 16:00", today.Text);
        Assert.Contains("Сегодня на 60 мин больше, чем в среднем (30 мин)", today.Text);

        var applications = context.CommandService.TryBuildCallbackReply(
            TokenA,
            ChatId,
            TelegramBotView.Applications);
        Assert.NotNull(applications);
        Assert.Contains("Приложения за 7 дней", applications.Text);
        Assert.Contains("1. game.exe — 4 ч · 89%", applications.Text);
        Assert.Contains("2. browser.exe — 30 мин · 11%", applications.Text);
        Assert.NotNull(applications.ChartPng);
        Assert.Equal("timeguard-applications.png", applications.ChartFileName);
        AssertNavigationKeyboard(applications.InlineKeyboard, TelegramBotView.Applications);

        var emptyContext = new TelegramBotTestContext(initialSettings: LinkedSettings());
        using (emptyContext)
        {
            Assert.True(emptyContext.Service.ReportTokenValid(TokenA, "TimeGuardTestBot"));
            emptyContext.RuntimeState.StatisticsHandler = days => new UsageStatistics(
                Enumerable.Range(0, days)
                    .Select(index => new UsageDaySummary(
                        new DateOnly(2026, 12, 28).AddDays(index - days + 1),
                        3 * 60 * 60_000L,
                        0,
                        3 * 60 * 60_000L,
                        false,
                        index == days - 1,
                        new Dictionary<string, long>()))
                    .ToList());
            var emptyApps = emptyContext.CommandService.TryBuildCallbackReply(
                TokenA,
                ChatId,
                TelegramBotView.Applications);
            Assert.NotNull(emptyApps);
            Assert.Contains("Расхода по приложениям за 7 дней пока нет.", emptyApps.Text);
        }

        Assert.Null(context.CommandService.TryBuildCallbackReply(TokenA, 666, TelegramBotView.Status));
    }

    [Fact]
    public async Task Navigation_callbacks_edit_same_message_and_answer_toast_without_new_messages()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());
        context.RuntimeState.Status = SampleStatus();
        context.RuntimeState.StatisticsHandler = SampleStatistics;
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return
                [
                    CallbackUpdate(
                        1,
                        ChatId,
                        MessageId,
                        "cb-refresh",
                        TelegramBotCallbackData.ForView(TelegramBotView.Status)),
                    CallbackUpdate(
                        2,
                        ChatId,
                        MessageId,
                        "cb-today",
                        TelegramBotCallbackData.ForView(TelegramBotView.Today)),
                    CallbackUpdate(
                        3,
                        ChatId,
                        MessageId,
                        "cb-week",
                        TelegramBotCallbackData.ForView(TelegramBotView.Week)),
                    CallbackUpdate(
                        4,
                        ChatId,
                        MessageId,
                        "cb-apps",
                        TelegramBotCallbackData.ForView(TelegramBotView.Applications)),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Client.EditedMessages.Count == 4
                    && context.Client.AnsweredCallbacks.Count == 4
                    && context.Client.GetUpdatesCalls.Count >= 2,
                "обработка навигационных callback-кнопок");
        });

        Assert.Empty(context.Client.SentMessages);
        Assert.Empty(context.Client.SentPhotos);
        var edits = context.Client.EditedMessages;
        Assert.All(edits, edited =>
        {
            Assert.Equal(TokenA, edited.Token);
            Assert.Equal(ChatId, edited.ChatId);
            Assert.Equal(MessageId, edited.MessageId);
            Assert.Equal(TelegramParseMode.Html, edited.ParseMode);
            Assert.NotNull(edited.Keyboard);
        });
        Assert.Contains("Статус TimeGuard", edits[0].Text);
        Assert.Contains("Сводка за 2026-12-28", edits[1].Text);
        Assert.Contains("Сводка за неделю", edits[2].Text);
        Assert.Contains("Приложения за 7 дней", edits[3].Text);
        AssertNavigationKeyboard(edits[0].Keyboard, TelegramBotView.Status);
        AssertNavigationKeyboard(edits[1].Keyboard, TelegramBotView.Today);
        AssertNavigationKeyboard(edits[2].Keyboard, TelegramBotView.Week);
        AssertNavigationKeyboard(edits[3].Keyboard, TelegramBotView.Applications);

        var answers = context.Client.AnsweredCallbacks;
        Assert.Equal(
            ["cb-refresh", "cb-today", "cb-week", "cb-apps"],
            answers.Select(answer => answer.CallbackQueryId).ToArray());
        Assert.Equal(
            ["Статус обновлён.", "Сводка за сегодня.", "Сводка за неделю.", "Приложения за 7 дней."],
            answers.Select(answer => answer.Text ?? string.Empty).ToArray());
    }

    [Fact]
    public async Task Invalid_navigation_callbacks_get_toast_without_editing_or_sending()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return
                [
                    CallbackUpdate(
                        10,
                        999,
                        MessageId,
                        "cb-foreign",
                        TelegramBotCallbackData.ForView(TelegramBotView.Status)),
                    CallbackUpdate(11, ChatId, MessageId, "cb-unknown", "tgnav:unknown"),
                    CallbackUpdate(
                        12,
                        ChatId,
                        0,
                        "cb-no-message-id",
                        TelegramBotCallbackData.ForView(TelegramBotView.Today)),
                    CallbackUpdate(
                        13,
                        ChatId,
                        MessageId,
                        "cb-missing-message",
                        TelegramBotCallbackData.ForView(TelegramBotView.Status),
                        includeMessage: false),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Client.AnsweredCallbacks.Count == 4
                    && context.Client.GetUpdatesCalls.Count >= 2,
                "ответы-тосты на некорректные навигационные callback");
        });

        Assert.Empty(context.Client.EditedMessages);
        Assert.Empty(context.Client.SentMessages);
        Assert.Empty(context.Client.SentPhotos);
        Assert.Equal(
            ["Действие недоступно.", "Действие недоступно.", "Сообщение недоступно.", "Действие недоступно."],
            context.Client.AnsweredCallbacks.Select(answer => answer.Text ?? string.Empty).ToArray());
    }

    [Fact]
    public async Task Navigation_callbacks_from_photo_card_edit_media_in_place_with_caption_and_keyboard()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());
        context.RuntimeState.Status = SampleStatus();
        context.RuntimeState.StatisticsHandler = SampleStatistics;
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return
                [
                    CallbackUpdate(
                        30,
                        ChatId,
                        MessageId,
                        "cb-photo-status",
                        TelegramBotCallbackData.ForView(TelegramBotView.Status),
                        withPhoto: true),
                    CallbackUpdate(
                        31,
                        ChatId,
                        MessageId,
                        "cb-photo-today",
                        TelegramBotCallbackData.ForView(TelegramBotView.Today),
                        withPhoto: true),
                    CallbackUpdate(
                        32,
                        ChatId,
                        MessageId,
                        "cb-photo-week",
                        TelegramBotCallbackData.ForView(TelegramBotView.Week),
                        withPhoto: true),
                    CallbackUpdate(
                        33,
                        ChatId,
                        MessageId,
                        "cb-photo-apps",
                        TelegramBotCallbackData.ForView(TelegramBotView.Applications),
                        withPhoto: true),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Client.EditedMedia.Count == 4
                    && context.Client.AnsweredCallbacks.Count == 4
                    && context.Client.GetUpdatesCalls.Count >= 2,
                "редактирование фото-карточки навигационными кнопками");
        });

        Assert.Empty(context.Client.SentMessages);
        Assert.Empty(context.Client.SentPhotos);
        Assert.Empty(context.Client.EditedMessages);
        var edits = context.Client.EditedMedia;
        Assert.All(edits, edited =>
        {
            Assert.Equal(ChatId, edited.ChatId);
            Assert.Equal(MessageId, edited.MessageId);
            Assert.Equal(TelegramParseMode.Html, edited.ParseMode);
            Assert.InRange(edited.Caption.Length, 1, TelegramMessageFormatter.MaxCaptionLength);
            Assert.NotNull(edited.Keyboard);
            Assert.True(edited.Photo.Length > 2000);
        });
        Assert.Equal(
            ["timeguard-status.png", "timeguard-today.png", "timeguard-week.png", "timeguard-applications.png"],
            edits.Select(edited => edited.FileName).ToArray());
        AssertNavigationKeyboard(edits[0].Keyboard, TelegramBotView.Status);
        AssertNavigationKeyboard(edits[1].Keyboard, TelegramBotView.Today);
        AssertNavigationKeyboard(edits[2].Keyboard, TelegramBotView.Week);
        AssertNavigationKeyboard(edits[3].Keyboard, TelegramBotView.Applications);
        Assert.Contains(
            context.Client.ChatActions,
            call => call.ChatId == ChatId && call.Action == "typing");
        Assert.Equal(
            ["Статус обновлён.", "Сводка за сегодня.", "Сводка за неделю.", "Приложения за 7 дней."],
            context.Client.AnsweredCallbacks.Select(answer => answer.Text ?? string.Empty).ToArray());
    }

    [Fact]
    public async Task Message_not_modified_is_ignored_and_callback_still_gets_toast()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());
        context.RuntimeState.Status = SampleStatus();
        context.Client.EditMessageTextHandler = (_, _, _, _, _) =>
            Task.FromException<TelegramMessage>(
                new TelegramBotApiException(
                    "editMessageText",
                    400,
                    "Bad Request: message is not modified: specified new message content and reply markup are exactly the same"));
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return
                [
                    CallbackUpdate(
                        40,
                        ChatId,
                        MessageId,
                        "cb-same",
                        TelegramBotCallbackData.ForView(TelegramBotView.Status)),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Client.AnsweredCallbacks.Count == 1,
                "тост после message is not modified");
        });

        var answer = Assert.Single(context.Client.AnsweredCallbacks);
        Assert.Equal("cb-same", answer.CallbackQueryId);
        Assert.Equal("Статус обновлён.", answer.Text);
        Assert.DoesNotContain(
            context.WorkerLogger.Entries,
            entry => entry.Message.Contains("Не удалось обновить сообщение Telegram-бота", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Navigation_edit_failure_still_answers_callback_with_short_toast()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());
        context.RuntimeState.Status = SampleStatus();
        context.Client.EditMessageTextHandler = (_, _, _, _, _) =>
            Task.FromException<TelegramMessage>(
                new TelegramBotApiException("editMessageText", null, "Сбой редактирования"));
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return
                [
                    CallbackUpdate(
                        20,
                        ChatId,
                        MessageId,
                        "cb-failed-edit",
                        TelegramBotCallbackData.ForView(TelegramBotView.Status)),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Client.AnsweredCallbacks.Count == 1,
                "ответ-тост после ошибки редактирования");
        });

        var answer = Assert.Single(context.Client.AnsweredCallbacks);
        Assert.Equal("cb-failed-edit", answer.CallbackQueryId);
        Assert.Equal("Не удалось обновить сообщение.", answer.Text);
        Assert.Contains(
            context.WorkerLogger.Entries,
            entry => entry.Message.Contains("Не удалось обновить сообщение Telegram-бота", StringComparison.Ordinal));
        Assert.DoesNotContain(
            context.WorkerLogger.Entries,
            entry => entry.Message.Contains(TokenA, StringComparison.Ordinal));
    }
}
