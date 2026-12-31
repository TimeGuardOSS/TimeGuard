using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramBotWorkerTests
{
    private const string TokenA = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const string TokenB = "987654321:ZYXWVUTSRQPONMLKJIHGFEDCBA_987654321-zyx";

    private static TelegramUpdate TextUpdate(long updateId, long chatId, string text, string? title = null) =>
        new()
        {
            UpdateId = updateId,
            Message = new TelegramMessage
            {
                MessageId = updateId,
                Chat = new TelegramChat { Id = chatId, Type = "group", Title = title },
                From = new TelegramUser { Id = 100, IsBot = false, FirstName = "Родитель" },
                Text = text,
            },
        };

    [Fact]
    public async Task Worker_without_token_idles_and_wakes_after_token_saved()
    {
        using var context = new TelegramBotTestContext();

        await context.RunWorkerAsync(async () =>
        {
            await Task.Delay(100);
            Assert.Empty(context.Client.GetMeTokens);

            context.Service.SetToken(TokenA);

            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready,
                "статус Ready после проверки токена");
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 1,
                "запуск long polling");
            var poll = context.Client.GetUpdatesCalls[0];
            Assert.Equal(TokenA, poll.Token);
            Assert.Equal(0, poll.Offset);
            Assert.Equal(1, poll.TimeoutSeconds);
        });
    }

    [Fact]
    public async Task SetToken_returns_before_getMe_and_checking_changes_to_ready()
    {
        using var context = new TelegramBotTestContext();
        var gate = new TaskCompletionSource<TelegramBotInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Client.GetMeHandler = (_, _) => gate.Task;

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);

            var immediate = context.Service.GetSnapshot();
            Assert.True(immediate.TokenConfigured);
            Assert.Equal(TelegramBotStatus.Checking, immediate.Status);
            Assert.Null(immediate.BotUsername);

            await context.WaitUntilAsync(
                () => context.Client.GetMeTokens.Count == 1,
                "вызов getMe");
            Assert.Equal(TelegramBotStatus.Checking, context.Service.GetSnapshot().Status);

            gate.SetResult(new TelegramBotInfo
            {
                Id = 42,
                IsBot = true,
                FirstName = "TimeGuard",
                Username = "TimeGuardTestBot",
            });

            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready,
                "статус Ready");
            var ready = context.Service.GetSnapshot();
            Assert.Equal("TimeGuardTestBot", ready.BotUsername);
            Assert.Null(ready.LastError);
            Assert.Equal("TimeGuardTestBot", context.LoadSettings().BotUsername);
        });
    }

    [Fact]
    public async Task Unauthorized_token_moves_to_error_without_polling_and_next_token_restarts_worker()
    {
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings { Token = TokenA });
        context.Client.GetMeHandler = (token, _) =>
        {
            if (token == TokenA)
            {
                return Task.FromException<TelegramBotInfo>(
                    new TelegramBotApiException("getMe", 401, $"Unauthorized {token}"));
            }

            return Task.FromResult(new TelegramBotInfo
            {
                Id = 43,
                IsBot = true,
                FirstName = "TimeGuard",
                Username = "SecondGuardBot",
            });
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Error,
                "статус Error для отклонённого токена");
            var failed = context.Service.GetSnapshot();
            Assert.NotNull(failed.LastError);
            Assert.DoesNotContain(TokenA, failed.LastError);
            Assert.Empty(context.Client.GetUpdatesCalls);
            Assert.DoesNotContain(
                context.WorkerLogger.Entries,
                entry => entry.Message.Contains(TokenA, StringComparison.Ordinal));

            context.Service.SetToken(TokenB);

            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready,
                "статус Ready для нового токена");
            Assert.Equal("SecondGuardBot", context.Service.GetSnapshot().BotUsername);
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 1,
                "long polling нового токена");
            Assert.Equal(TokenB, context.Client.GetUpdatesCalls[0].Token);
            Assert.All(context.Client.GetUpdatesCalls, call => Assert.NotEqual(TokenA, call.Token));
        });
    }

    [Fact]
    public async Task Token_change_cancels_old_polling_and_restarts_with_new_token()
    {
        using var context = new TelegramBotTestContext();
        context.Client.GetMeHandler = (token, _) => Task.FromResult(new TelegramBotInfo
        {
            Id = 42,
            IsBot = true,
            FirstName = "TimeGuard",
            Username = token == TokenA ? "FirstGuardBot" : "SecondGuardBot",
        });
        context.Client.GetUpdatesHandler = async (_, _, _, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 1,
                "long polling старого токена");

            context.Service.SetToken(TokenB);

            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready
                    && context.Service.GetSnapshot().BotUsername == "SecondGuardBot",
                "готовность нового токена");
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Any(call => call.Token == TokenB),
                "long polling нового токена");
            Assert.Equal(TokenA, context.Client.GetUpdatesCalls[0].Token);
            Assert.Equal(TokenB, context.Client.GetUpdatesCalls[^1].Token);
        });
    }

    [Fact]
    public async Task Polling_acknowledges_updates_by_setting_offset_to_max_update_id_plus_one()
    {
        using var context = new TelegramBotTestContext();
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return
                [
                    TextUpdate(10, 555, "просто сообщение"),
                    TextUpdate(12, 556, "ещё сообщение"),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);

            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 2,
                "второй запрос getUpdates с новым offset");
            Assert.Equal([0L, 13L], context.Client.GetUpdatesCalls.Select(call => call.Offset).ToArray());
            Assert.Empty(context.Client.SentMessages);
        });
    }

    [Fact]
    public async Task Pairing_start_code_links_one_chat_rejects_others_and_ignores_unlinked_messages()
    {
        using var context = new TelegramBotTestContext();
        var codeReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? code = null;
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                await codeReady.Task.WaitAsync(cancellationToken);
                var currentCode = code!;
                return
                [
                    TextUpdate(20, 555, $"/start {currentCode.ToLowerInvariant()}", "Родитель"),
                    TextUpdate(21, 666, $"/start {currentCode}", "Чужой чат"),
                    TextUpdate(22, 777, "обычное сообщение"),
                    TextUpdate(23, 888, "/start WRONG234", "Ещё чат"),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);
            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready,
                "готовность бота");
            code = context.Service.CreatePairingCode().PairingCode!;
            codeReady.SetResult();

            await context.WaitUntilAsync(
                () => context.Client.SentMessages.Count == 3,
                "ответы на команды привязки");

            var linked = context.Client.SentMessages.Single(message => message.ChatId == 555);
            Assert.Contains("привязан", linked.Text);
            Assert.DoesNotContain(
                context.Client.SentMessages,
                message => message.ChatId == 777);
            Assert.Contains(
                context.Client.SentMessages,
                message => message.ChatId == 666 && message.Text.Contains("недействителен"));
            Assert.Contains(
                context.Client.SentMessages,
                message => message.ChatId == 888 && message.Text.Contains("недействителен"));

            var snapshot = context.Service.GetSnapshot();
            Assert.True(snapshot.IsChatLinked);
            Assert.Equal("Родитель", snapshot.LinkedChatTitle);
            Assert.Null(snapshot.PairingCode);
            Assert.Equal(555, context.LoadSettings().ChatId);

            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 2,
                "подтверждение offset после пачки обновлений");
            Assert.Equal(24, context.Client.GetUpdatesCalls[1].Offset);
        });
    }

    [Fact]
    public async Task Expired_pairing_code_is_rejected_and_does_not_link_chat()
    {
        using var context = new TelegramBotTestContext();
        var codeReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? code = null;
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                await codeReady.Task.WaitAsync(cancellationToken);
                return [TextUpdate(30, 555, $"/start {code}", "Родитель")];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);
            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready,
                "готовность бота");
            code = context.Service.CreatePairingCode().PairingCode!;
            context.Time.Advance(TimeSpan.FromMinutes(10));
            codeReady.SetResult();

            await context.WaitUntilAsync(
                () => context.Client.SentMessages.Count == 1,
                "отказ для просроченного кода");
            Assert.Contains("недействителен", context.Client.SentMessages[0].Text);
            Assert.False(context.Service.GetSnapshot().IsChatLinked);
            Assert.Null(context.LoadSettings().ChatId);
        });
    }

    [Fact]
    public async Task Start_without_code_in_unlinked_chat_asks_for_pairing_code()
    {
        using var context = new TelegramBotTestContext();
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return
                [
                    TextUpdate(80, 555, "/start"),
                    TextUpdate(81, 556, "/start@TimeGuardTestBot"),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);

            await context.WaitUntilAsync(
                () => context.Client.SentMessages.Count == 2,
                "ответы на /start без кода");
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 2,
                "подтверждение offset после /start без кода");

            Assert.Equal([555L, 556L], context.Client.SentMessages.Select(m => m.ChatId).ToArray());
            Assert.All(context.Client.SentMessages, message =>
            {
                Assert.Null(message.Keyboard);
                Assert.Equal(TelegramParseMode.Html, message.ParseMode);
                Assert.Contains("не привязан", message.Text);
                Assert.Contains("код привязки", message.Text);
                Assert.Contains("/start &lt;код&gt;", message.Text);
                Assert.Contains("Настройки", message.Text);
                Assert.Contains("Telegram", message.Text);
            });
            Assert.False(context.Service.GetSnapshot().IsChatLinked);
        });
    }

    [Fact]
    public async Task Start_without_code_in_linked_chat_reports_already_linked()
    {
        const long chatId = 555;
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings
            {
                Token = TokenA,
                BotUsername = "TimeGuardTestBot",
                ChatId = chatId,
                ChatTitle = "Родитель",
            });
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return
                [
                    TextUpdate(90, chatId, "/start"),
                    TextUpdate(91, chatId, "/start@TimeGuardTestBot"),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Client.SentMessages.Count == 2,
                "ответы на /start в привязанном чате");
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 2,
                "подтверждение offset после /start");

            Assert.All(context.Client.SentMessages, message =>
            {
                Assert.Equal(chatId, message.ChatId);
                Assert.Null(message.Keyboard);
                Assert.Equal(TelegramParseMode.Html, message.ParseMode);
                Assert.Contains("уже привязан", message.Text);
                Assert.Contains("/help", message.Text);
                Assert.DoesNotContain("не привязан", message.Text);
            });
            Assert.True(context.Service.GetSnapshot().IsChatLinked);
        });
    }

    [Fact]
    public async Task Linked_chat_commands_return_help_status_and_today_with_active_request()
    {
        const long chatId = 555;
        const string childSid = "S-1-5-21-1000-2000-3000-1001";
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings
            {
                Token = TokenA,
                BotUsername = "TimeGuardTestBot",
                ChatId = chatId,
                ChatTitle = "Родитель",
            });
        context.RuntimeState.Status = new TimeGuardStatus(
            LogicalDay: new DateOnly(2026, 12, 28),
            Limit: TimeSpan.FromHours(3),
            Spent: TimeSpan.FromMinutes(90),
            Remaining: TimeSpan.FromMinutes(90),
            IsExhausted: false,
            ClockRollbackDetected: false,
            SpentByAppMs: new Dictionary<string, long>
            {
                [@"C:\Games\game.exe"] = 60 * 60_000L,
                [@"C:\Apps\browser.exe"] = 25 * 60_000L,
                [@"C:\Apps\chat.exe"] = 5 * 60_000L,
                [@"C:\Apps\zero.exe"] = 0,
            },
            DayChanged: false,
            Bonus: TimeSpan.FromMinutes(15));
        var readyForUpdates = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                await readyForUpdates.Task.WaitAsync(cancellationToken);
                return
                [
                    TextUpdate(50, chatId, "/help"),
                    TextUpdate(51, chatId, "/status"),
                    TextUpdate(52, chatId, "/today"),
                    TextUpdate(53, chatId, "/status@TimeGuardTestBot"),
                    TextUpdate(54, chatId, "/unknown"),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready
                    && context.Client.GetUpdatesCalls.Count == 1,
                "готовность бота");
            context.RequestsService.CreateRequest(childSid, "Иван", 15);
            readyForUpdates.SetResult();

            await context.WaitUntilAsync(
                () => context.Client.SentPhotos.Count == 3
                    && context.Client.SentMessages.Count == 2,
                "ответы на команды привязанного чата");
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 2,
                "подтверждение offset после команд");

            var helpMessage = Assert.Single(
                context.Client.SentMessages,
                message => message.Keyboard is null);
            Assert.Equal(TokenA, helpMessage.Token);
            Assert.Equal(chatId, helpMessage.ChatId);
            Assert.Equal(TelegramParseMode.Html, helpMessage.ParseMode);
            Assert.Contains(
                context.Client.SentMessages,
                message => message.Keyboard is not null
                    && message.Keyboard.SelectMany(row => row).Any(button => button.Text == "Одобрить +15"));
            Assert.Contains(
                context.Client.ChatActions,
                call => call.Token == TokenA && call.ChatId == chatId && call.Action == "typing");

            var charts = context.Client.SentPhotos;
            Assert.Equal(3, charts.Count);
            Assert.Equal(
                ["timeguard-status.png", "timeguard-today.png", "timeguard-status.png"],
                charts.Select(photo => photo.FileName).ToArray());
            Assert.All(charts, photo =>
            {
                Assert.Equal(TokenA, photo.Token);
                Assert.Equal(chatId, photo.ChatId);
                Assert.Equal(TelegramParseMode.Html, photo.ParseMode);
                Assert.NotNull(photo.Caption);
                Assert.NotNull(photo.Keyboard);
                Assert.True(photo.Photo.Length > 2000);
                Assert.Equal(
                    [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
                    photo.Photo[..8]);
                Assert.DoesNotContain(TokenA, photo.Caption);
            });

            var help = helpMessage.Text;
            Assert.Contains("<b>TimeGuard</b>", help);
            Assert.Contains("/status", help);
            Assert.Contains("/today", help);
            Assert.Contains("/help", help);
            Assert.Contains("Одобрить", help);
            Assert.Contains("Отклонить", help);
            Assert.Contains("/start &lt;код&gt;", help);

            var status = charts[0].Caption!;
            Assert.Contains("<b>Статус TimeGuard</b>", status);
            Assert.Contains("Логический день: 2026-12-28", status);
            Assert.Contains("Остаток: 1 ч 30 мин — это 50% лимита", status);
            Assert.Contains("▓▓▓░░░", status);
            Assert.Contains("До сброса: 18 ч (в 04:00)", status);
            Assert.Contains("Лимит: 3 ч", status);
            Assert.Contains("Израсходовано: 1 ч 30 мин", status);
            Assert.Contains("Бонус: +15 мин", status);
            Assert.Contains("Лимит исчерпан: нет", status);
            Assert.Contains("Активная заявка: да (1).", status);
            Assert.Contains("+15 мин", status);
            Assert.Contains("действует до 10:10", status);
            Assert.Contains("(через 10 мин)", status);

            var today = charts[1].Caption!;
            Assert.Contains("Сводка за 2026-12-28", today);
            Assert.Contains("Лимит: 3 ч", today);
            Assert.Contains("Израсходовано: 1 ч 30 мин", today);
            Assert.Contains("Остаток: 1 ч 30 мин — это 50% лимита", today);
            Assert.Contains("▓▓▓░░░", today);
            Assert.Contains("До сброса: 18 ч (в 04:00)", today);
            Assert.Contains("Бонус: +15 мин", today);
            Assert.Contains("Топ приложений:", today);
            Assert.Contains("1. game.exe — 1 ч", today);
            Assert.Contains("1. game.exe — 1 ч · 67%", today);
            Assert.Contains("2. browser.exe — 25 мин · 28%", today);
            Assert.Contains("3. chat.exe — 5 мин · 6%", today);
            Assert.DoesNotContain("zero.exe", today);
            Assert.DoesNotContain(@"C:\Games", today);

            Assert.Equal(status, charts[2].Caption);
            Assert.All(
                context.Client.SentMessages,
                message => Assert.DoesNotContain(TokenA, message.Text));
        });
    }

    [Fact]
    public async Task Foreign_chat_commands_are_ignored_while_linked_chat_receives_help()
    {
        const long linkedChatId = 555;
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings
            {
                Token = TokenA,
                BotUsername = "TimeGuardTestBot",
                ChatId = linkedChatId,
                ChatTitle = "Родитель",
            });
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return
                [
                    TextUpdate(60, 666, "/help"),
                    TextUpdate(61, 666, "/status"),
                    TextUpdate(62, 666, "/today"),
                    TextUpdate(63, linkedChatId, "/help"),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 2,
                "обработка пачки команд");
            var reply = Assert.Single(context.Client.SentMessages);
            Assert.Equal(linkedChatId, reply.ChatId);
            Assert.Contains("TimeGuard", reply.Text);
            Assert.Contains("/status", reply.Text);
            Assert.Empty(context.Client.SentPhotos);
        });
    }

    [Fact]
    public async Task Unlinked_chat_accepts_only_start_code_and_ignores_commands()
    {
        const long chatId = 777;
        using var context = new TelegramBotTestContext();
        var codeReady = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                var code = await codeReady.Task.WaitAsync(cancellationToken);
                return
                [
                    TextUpdate(70, chatId, "/help"),
                    TextUpdate(71, chatId, "/status"),
                    TextUpdate(72, chatId, "/today"),
                    TextUpdate(73, chatId, $"/start {code}", "Родитель"),
                    TextUpdate(74, 666, "/help"),
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);
            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready
                    && context.Client.GetUpdatesCalls.Count == 1,
                "готовность бота");
            var code = context.Service.CreatePairingCode().PairingCode!;
            codeReady.SetResult(code);

            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 2,
                "обработка команд и привязки");
            var reply = Assert.Single(context.Client.SentMessages);
            Assert.Equal(chatId, reply.ChatId);
            Assert.Contains("привязан", reply.Text);
            Assert.Empty(context.Client.SentPhotos);
            Assert.True(context.Service.GetSnapshot().IsChatLinked);
        });
    }

    [Fact]
    public void Status_and_today_commands_handle_empty_usage_without_active_request()
    {
        const long chatId = 555;
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings
            {
                Token = TokenA,
                BotUsername = "TimeGuardTestBot",
                ChatId = chatId,
                ChatTitle = "Родитель",
            });
        Assert.True(context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot"));
        context.RuntimeState.Status = new TimeGuardStatus(
            LogicalDay: new DateOnly(2026, 12, 28),
            Limit: TimeSpan.FromHours(3),
            Spent: TimeSpan.Zero,
            Remaining: TimeSpan.FromHours(3),
            IsExhausted: false,
            ClockRollbackDetected: false,
            SpentByAppMs: new Dictionary<string, long>(),
            DayChanged: false);

        var statusReply = context.CommandService.TryBuildReply(TokenA, chatId, "/status");
        Assert.NotNull(statusReply);
        var status = statusReply.Text;
        Assert.Contains("Остаток: 3 ч — это 100% лимита", status);
        Assert.Contains("▓▓▓▓▓▓", status);
        Assert.Contains("До сброса: 18 ч (в 04:00)", status);
        Assert.Contains("Израсходовано: 0 мин", status);
        Assert.Contains("Лимит исчерпан: нет", status);
        Assert.DoesNotContain("Бонус:", status);
        Assert.Contains("Активная заявка: нет.", status);
        Assert.NotNull(statusReply.InlineKeyboard);
        Assert.NotNull(statusReply.ChartPng);
        Assert.Equal("timeguard-status.png", statusReply.ChartFileName);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], statusReply.ChartPng[..8]);

        var todayReply = context.CommandService.TryBuildReply(TokenA, chatId, "/today");
        Assert.NotNull(todayReply);
        var today = todayReply.Text;
        Assert.Contains("Сводка за 2026-12-28", today);
        Assert.Contains("Расхода по приложениям пока нет.", today);
        Assert.DoesNotContain("Топ приложений:", today);
        Assert.NotNull(todayReply.InlineKeyboard);
        Assert.NotNull(todayReply.ChartPng);
        Assert.Equal("timeguard-today.png", todayReply.ChartFileName);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], todayReply.ChartPng[..8]);

        Assert.Null(context.CommandService.TryBuildReply(TokenA, 666, "/status"));
        Assert.Null(context.CommandService.TryBuildReply(TokenA, chatId, "/unknown"));
        Assert.Null(context.CommandService.TryBuildReply(TokenA, chatId, "просто текст"));
        var helpReply = context.CommandService.TryBuildReply(TokenA, chatId, "/HELP@TimeGuardTestBot");
        Assert.NotNull(helpReply);
        Assert.Null(helpReply.InlineKeyboard);
        Assert.Null(helpReply.ChartPng);
        Assert.Null(helpReply.ChartFileName);
    }

    [Fact]
    public void Today_command_html_escapes_application_names_and_status_uses_configured_reset_hour()
    {
        const long chatId = 555;
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings
            {
                Token = TokenA,
                BotUsername = "TimeGuardTestBot",
                ChatId = chatId,
                ChatTitle = "Родитель",
            });
        Assert.True(context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot"));
        context.RuntimeState.ResetHour = 6;
        context.RuntimeState.Status = new TimeGuardStatus(
            LogicalDay: new DateOnly(2026, 12, 28),
            Limit: TimeSpan.FromHours(3),
            Spent: TimeSpan.FromMinutes(90),
            Remaining: TimeSpan.FromMinutes(90),
            IsExhausted: false,
            ClockRollbackDetected: false,
            SpentByAppMs: new Dictionary<string, long>
            {
                [@"C:\Apps\<game>&.exe"] = 45 * 60_000L,
                [@"C:\Apps\zero.exe"] = 0,
            },
            DayChanged: false);

        var today = context.CommandService.TryBuildReply(TokenA, chatId, "/today");
        Assert.NotNull(today);
        Assert.Contains("&lt;game&gt;&amp;.exe", today.Text);
        Assert.Contains("1. &lt;game&gt;&amp;.exe — 45 мин · 100%", today.Text);
        Assert.DoesNotContain("<game>", today.Text);
        Assert.Contains("До сброса: 20 ч (в 06:00)", today.Text);

        context.RuntimeState.Status = context.RuntimeState.Status with
        {
            Limit = TimeSpan.FromHours(3),
            Spent = TimeSpan.FromHours(4),
            Remaining = TimeSpan.Zero,
            IsExhausted = true,
            ClockRollbackDetected = true,
        };
        var status = context.CommandService.TryBuildReply(TokenA, chatId, "/status");
        Assert.NotNull(status);
        Assert.Contains("Остаток: 0 мин — это 0% лимита", status.Text);
        Assert.Contains("░░░░░░", status.Text);
        Assert.Contains("Лимит исчерпан: да", status.Text);
        Assert.Contains("Обнаружен откат системных часов.", status.Text);
    }

    [Fact]
    public async Task Worker_registers_command_menu_and_bot_descriptions_after_token_check()
    {
        using var context = new TelegramBotTestContext();

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);
            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready
                    && context.Client.SetMyCommandsCalls.Count == 1,
                "регистрация меню и описаний бота");
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Count == 1,
                "long polling после настройки профиля");
        });

        var commandsCall = Assert.Single(context.Client.SetMyCommandsCalls);
        Assert.Equal(TokenA, commandsCall.Token);
        Assert.Equal(
            ["status", "today", "week", "limits", "apps", "bonus", "pause", "resume", "help"],
            commandsCall.Commands.Select(command => command.Command).ToArray());
        Assert.All(commandsCall.Commands, command =>
        {
            Assert.False(string.IsNullOrWhiteSpace(command.Description));
            Assert.DoesNotContain('/', command.Command);
        });
        var descriptionCall = Assert.Single(context.Client.SetMyDescriptionCalls);
        Assert.Equal(TokenA, descriptionCall.Token);
        Assert.Equal(TelegramBotProfile.Description, descriptionCall.Description);
        Assert.InRange(descriptionCall.Description.Length, 1, 512);
        var shortDescriptionCall = Assert.Single(context.Client.SetMyShortDescriptionCalls);
        Assert.Equal(TokenA, shortDescriptionCall.Token);
        Assert.Equal(TelegramBotProfile.ShortDescription, shortDescriptionCall.ShortDescription);
        Assert.InRange(shortDescriptionCall.ShortDescription.Length, 1, 120);
    }

    [Fact]
    public async Task Worker_continues_polling_if_profile_setup_fails_without_leaking_token()
    {
        using var context = new TelegramBotTestContext();
        context.Client.SetMyCommandsHandler = (_, _, _) =>
            Task.FromException(new TelegramBotApiException("setMyCommands", null, $"сбой {TokenA}"));

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);
            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready
                    && context.Client.GetUpdatesCalls.Count == 1,
                "long polling после ошибки настройки профиля");
        });

        Assert.Single(context.Client.SetMyCommandsCalls);
        Assert.Single(context.Client.SetMyDescriptionCalls);
        Assert.Single(context.Client.SetMyShortDescriptionCalls);
        Assert.DoesNotContain(
            context.WorkerLogger.Entries,
            entry => entry.Message.Contains(TokenA, StringComparison.Ordinal));
        Assert.Contains(
            context.WorkerLogger.Entries,
            entry => entry.Message.Contains("Не удалось обновить меню команд", StringComparison.Ordinal));
        Assert.Equal(TelegramBotStatus.Ready, context.Service.GetSnapshot().Status);
    }

    [Fact]
    public async Task Worker_handles_other_button_then_custom_minutes_text_and_edits_same_card()
    {
        const long chatId = 987654321;
        const string childSid = "S-1-5-21-1000-2000-3000-1001";
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings
            {
                Token = TokenA,
                BotUsername = "TimeGuardTestBot",
                ChatId = chatId,
                ChatTitle = "Родитель",
            });
        var callbackReady = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                var data = await callbackReady.Task.WaitAsync(cancellationToken);
                return
                [
                    new TelegramUpdate
                    {
                        UpdateId = 30,
                        CallbackQuery = new TelegramCallbackQuery
                        {
                            Id = "cb-other",
                            Data = data,
                            From = new TelegramUser { Id = 100, FirstName = "Родитель" },
                            Message = new TelegramMessage
                            {
                                MessageId = 1,
                                Chat = new TelegramChat { Id = chatId, Type = "private" },
                            },
                        },
                    },
                    new TelegramUpdate
                    {
                        UpdateId = 31,
                        Message = new TelegramMessage
                        {
                            MessageId = 32,
                            Chat = new TelegramChat { Id = chatId, Type = "private" },
                            From = new TelegramUser { Id = 100, FirstName = "Мама" },
                            Text = "45",
                        },
                    },
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready
                    && context.Client.GetUpdatesCalls.Count == 1,
                "готовность бота");
            var created = context.RequestsService.CreateRequest(childSid, "Иван", 25);
            var sent = Assert.Single(context.Client.SentMessages);
            var otherButton = sent.Keyboard!
                .SelectMany(row => row)
                .Single(button => button.Text == "Другое");
            callbackReady.SetResult(otherButton.CallbackData);

            await context.WaitUntilAsync(
                () => context.Client.EditedMessages.Count == 2
                    && context.RuntimeState.GrantCalls == 1
                    && context.Client.GetUpdatesCalls.Any(call => call.Offset == 32),
                "обработка «Другое» и ответа количеством минут");
            Assert.Equal(created.Id, context.LoadRequests().Requests.Single().Request.Id);
        });

        Assert.Equal([TimeSpan.FromMinutes(45)], context.RuntimeState.GrantedExtras);
        Assert.NotNull(context.Client.EditedMessages[0].Keyboard);
        Assert.Contains("Напишите количество минут сообщением в чат", context.Client.EditedMessages[0].Text);
        var finalCard = context.Client.EditedMessages[1];
        Assert.Equal(1, finalCard.MessageId);
        Assert.Null(finalCard.Keyboard);
        Assert.Contains("✅ <b>Одобрено</b>: +45 мин", finalCard.Text);
        Assert.Contains("Решил: Мама", finalCard.Text);
        Assert.Single(context.Client.SentMessages);
        Assert.Equal(
            "Напишите число минут в чат (1–1440).",
            Assert.Single(context.Client.AnsweredCallbacks).Text);
    }

    [Fact]
    public void Backoff_delay_grows_exponentially_and_is_capped_at_sixty_seconds()
    {
        using var context = new TelegramBotTestContext();

        var delays = Enumerable.Range(0, 9)
            .Select(context.Worker.GetBackoffDelay)
            .ToArray();

        Assert.Equal(
            [
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(4),
                TimeSpan.FromSeconds(8),
                TimeSpan.FromSeconds(16),
                TimeSpan.FromSeconds(32),
                TimeSpan.FromSeconds(60),
                TimeSpan.FromSeconds(60),
                TimeSpan.FromSeconds(60),
            ],
            delays);
    }

    [Fact]
    public async Task Worker_processes_approval_callback_from_linked_chat_and_grants_time()
    {
        const long chatId = 987654321;
        const string childSid = "S-1-5-21-1000-2000-3000-1001";
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings
            {
                Token = TokenA,
                BotUsername = "TimeGuardTestBot",
                ChatId = chatId,
                ChatTitle = "Родитель",
            });
        var callbackReady = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                var data = await callbackReady.Task.WaitAsync(cancellationToken);
                return
                [
                    new TelegramUpdate
                    {
                        UpdateId = 40,
                        CallbackQuery = new TelegramCallbackQuery
                        {
                            Id = "cb-worker",
                            Data = data,
                            From = new TelegramUser { Id = 100, FirstName = "Родитель" },
                            Message = new TelegramMessage
                            {
                                MessageId = 1,
                                Chat = new TelegramChat { Id = chatId, Type = "private" },
                            },
                        },
                    },
                ];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Service.GetSnapshot().Status == TelegramBotStatus.Ready
                    && context.Client.GetUpdatesCalls.Count == 1,
                "готовность бота и первый long polling");

            var created = context.RequestsService.CreateRequest(childSid, "Иван", 15);
            var sent = Assert.Single(context.Client.SentMessages);
            var approveButton = sent.Keyboard![0][0];
            Assert.Equal("Одобрить +15", approveButton.Text);
            Assert.Equal(ExtraTimeCallbackData.ForApprove(created.Id, 15), approveButton.CallbackData);
            callbackReady.SetResult(approveButton.CallbackData);

            await context.WaitUntilAsync(
                () => context.RuntimeState.GrantCalls == 1
                    && context.Client.EditedMessages.Count == 1,
                "обработка callback и начисление времени");
            await context.WaitUntilAsync(
                () => context.Client.GetUpdatesCalls.Any(call => call.Offset == 41),
                "подтверждение offset callback-обновления");
        });

        Assert.Equal([TimeSpan.FromMinutes(15)], context.RuntimeState.GrantedExtras);
        Assert.Contains("✅ <b>Одобрено</b>: +15 мин", context.Client.EditedMessages[0].Text);
        Assert.Contains("Заявитель: Иван", context.Client.EditedMessages[0].Text);
        Assert.Contains("Решил: Родитель", context.Client.EditedMessages[0].Text);
        Assert.Null(context.Client.EditedMessages[0].Keyboard);
        Assert.Equal(TelegramParseMode.Html, context.Client.EditedMessages[0].ParseMode);
        Assert.Equal("cb-worker", Assert.Single(context.Client.AnsweredCallbacks).CallbackQueryId);
        Assert.Equal(ExtraTimeRequestStatus.Approved,
            Assert.Single(context.LoadRequests().Requests).Request.Status);
    }

    [Fact]
    public async Task Today_command_sends_single_photo_with_caption_truncated_to_telegram_limit()
    {
        const long chatId = 555;
        using var context = new TelegramBotTestContext(
            initialSettings: new TelegramSettings
            {
                Token = TokenA,
                BotUsername = "TimeGuardTestBot",
                ChatId = chatId,
                ChatTitle = "Родитель",
            });
        context.RuntimeState.Status = new TimeGuardStatus(
            LogicalDay: new DateOnly(2026, 12, 28),
            Limit: TimeSpan.FromHours(3),
            Spent: TimeSpan.FromMinutes(90),
            Remaining: TimeSpan.FromMinutes(90),
            IsExhausted: false,
            ClockRollbackDetected: false,
            SpentByAppMs: new Dictionary<string, long>
            {
                [@"C:\Apps\" + new string('x', 5000) + ".exe"] = 90 * 60_000L,
            },
            DayChanged: false);
        context.Client.GetUpdatesHandler = async (_, offset, _, cancellationToken) =>
        {
            if (offset == 0)
            {
                return [TextUpdate(60, chatId, "/today")];
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        };

        await context.RunWorkerAsync(async () =>
        {
            await context.WaitUntilAsync(
                () => context.Client.SentPhotos.Count == 1
                    && context.Client.GetUpdatesCalls.Count >= 2,
                "отправка фото-карточки за сегодня");
        });

        Assert.Empty(context.Client.SentMessages);
        var photo = Assert.Single(context.Client.SentPhotos);
        Assert.Equal(TelegramParseMode.Html, photo.ParseMode);
        Assert.NotNull(photo.Keyboard);
        Assert.NotNull(photo.Caption);
        Assert.True(photo.Caption!.Length <= TelegramMessageFormatter.MaxCaptionLength);
        Assert.EndsWith("…", photo.Caption);
        Assert.Contains(context.Client.ChatActions, call => call.ChatId == chatId && call.Action == "typing");
    }

    [Fact]
    public async Task Polling_errors_backoff_with_fake_clock_reset_after_success_and_log_are_throttled()
    {
        using var context = new TelegramBotTestContext();
        var calls = 0;
        context.Client.GetUpdatesHandler = (_, _, _, _) =>
        {
            calls++;
            return calls == 3
                ? Task.FromResult<IReadOnlyList<TelegramUpdate>>([])
                : Task.FromException<IReadOnlyList<TelegramUpdate>>(
                    new TelegramBotApiException("getUpdates", null, "Сетевая ошибка"));
        };

        await context.RunWorkerAsync(async () =>
        {
            context.Service.SetToken(TokenA);

            await context.WaitUntilAsync(
                () => context.Time.ScheduledDelays.Count == 1,
                "первая пауза backoff 1 с");
            Assert.Equal(TimeSpan.FromSeconds(1), context.Time.ScheduledDelays[0]);
            var failed = context.Service.GetSnapshot();
            Assert.Equal(TelegramBotStatus.Error, failed.Status);
            Assert.Equal(TelegramPollingState.Error, failed.PollingState);
            Assert.Contains("Сетевая ошибка", failed.LastPollingError);
            Assert.NotNull(failed.LastPollingErrorAtUtc);
            Assert.Null(failed.LastPollingSuccessAtUtc);

            context.Time.Advance(TimeSpan.FromSeconds(1));
            await context.WaitUntilAsync(
                () => context.Time.ScheduledDelays.Count == 2,
                "вторая пауза backoff 2 с");
            Assert.Equal(TimeSpan.FromSeconds(2), context.Time.ScheduledDelays[1]);

            context.Time.Advance(TimeSpan.FromSeconds(2));
            await context.WaitUntilAsync(
                () => context.Time.ScheduledDelays.Count == 3,
                "пауза после успеха снова 1 с");
            Assert.Equal(TimeSpan.FromSeconds(1), context.Time.ScheduledDelays[2]);
            var recovered = context.Service.GetSnapshot();
            Assert.Equal(context.Time.UtcNow, recovered.LastPollingSuccessAtUtc);
            Assert.Contains("Сетевая ошибка", recovered.LastPollingError);
            Assert.NotNull(recovered.LastPollingErrorAtUtc);
            Assert.NotEqual(failed.LastPollingErrorAtUtc, recovered.LastPollingErrorAtUtc);

            var warnings = context.WorkerLogger.Entries
                .Where(entry => entry.Level == LogLevel.Warning)
                .ToArray();
            Assert.Single(warnings);
            Assert.Contains("long polling", warnings[0].Message);
            Assert.DoesNotContain(TokenA, warnings[0].Message);
        });
    }
}
