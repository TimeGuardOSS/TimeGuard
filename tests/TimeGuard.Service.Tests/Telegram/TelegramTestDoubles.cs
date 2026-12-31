using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Service.Tests.Ipc;

namespace TimeGuard.Service.Tests.Telegram;

internal sealed class TelegramTestTimeProvider : TimeProvider
{
    private readonly object _sync = new();
    private readonly List<FakeTimer> _timers = [];
    private readonly List<TimeSpan> _scheduledDelays = [];
    private DateTimeOffset _utcNow = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    public DateTimeOffset UtcNow
    {
        get
        {
            lock (_sync)
            {
                return _utcNow;
            }
        }
        set
        {
            lock (_sync)
            {
                _utcNow = value;
            }
        }
    }

    public IReadOnlyList<TimeSpan> ScheduledDelays
    {
        get
        {
            lock (_sync)
            {
                return _scheduledDelays.ToArray();
            }
        }
    }

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new FakeTimer(this, callback, state);
        lock (_sync)
        {
            _timers.Add(timer);
        }

        timer.Change(dueTime, period);
        return timer;
    }

    public void Advance(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Время не может идти назад.");
        }

        List<(TimerCallback Callback, object? State)> due = [];
        lock (_sync)
        {
            _utcNow += delta;
            foreach (var timer in _timers.ToArray())
            {
                if (!timer.IsDue(_utcNow))
                {
                    continue;
                }

                timer.HandleFireLocked(_utcNow);
                if (timer.IsDisposed)
                {
                    _timers.Remove(timer);
                }

                due.Add((timer.Callback, timer.State));
            }
        }

        foreach (var (callback, state) in due)
        {
            callback(state);
        }
    }

    private sealed class FakeTimer : ITimer
    {
        private readonly TelegramTestTimeProvider _owner;
        private DateTimeOffset? _dueAt;
        private TimeSpan _period = Timeout.InfiniteTimeSpan;

        public FakeTimer(TelegramTestTimeProvider owner, TimerCallback callback, object? state)
        {
            _owner = owner;
            Callback = callback;
            State = state;
        }

        public TimerCallback Callback { get; }

        public object? State { get; }

        public bool IsDisposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_owner._sync)
            {
                if (IsDisposed)
                {
                    return false;
                }

                _period = period;
                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    _dueAt = null;
                    return true;
                }

                if (dueTime < TimeSpan.Zero)
                {
                    throw new ArgumentOutOfRangeException(nameof(dueTime), dueTime, "Некорректная задержка таймера.");
                }

                _dueAt = _owner._utcNow + dueTime;
                if (dueTime > TimeSpan.Zero)
                {
                    _owner._scheduledDelays.Add(dueTime);
                }

                return true;
            }
        }

        public void Dispose()
        {
            lock (_owner._sync)
            {
                if (IsDisposed)
                {
                    return;
                }

                IsDisposed = true;
                _owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        public bool IsDue(DateTimeOffset now) =>
            !IsDisposed && _dueAt is { } dueAt && dueAt <= now;

        public void HandleFireLocked(DateTimeOffset now)
        {
            if (_period == Timeout.InfiniteTimeSpan || _period <= TimeSpan.Zero)
            {
                IsDisposed = true;
                _dueAt = null;
                return;
            }

            _dueAt = now + _period;
        }
    }
}

internal sealed record GetUpdatesCall(string Token, long Offset, int TimeoutSeconds);

internal sealed record SentTelegramMessage(
    string Token,
    long ChatId,
    string Text,
    TelegramParseMode ParseMode,
    IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? Keyboard);

internal sealed record SentTelegramPhoto(
    string Token,
    long ChatId,
    byte[] Photo,
    string FileName,
    string? Caption,
    TelegramParseMode ParseMode,
    IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? Keyboard);

internal sealed record EditedTelegramMessage(
    string Token,
    long ChatId,
    long MessageId,
    string Text,
    TelegramParseMode ParseMode,
    IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? Keyboard);

internal sealed record EditedTelegramMedia(
    string Token,
    long ChatId,
    long MessageId,
    byte[] Photo,
    string FileName,
    string Caption,
    TelegramParseMode ParseMode,
    IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? Keyboard);

internal sealed record EditedTelegramCaption(
    string Token,
    long ChatId,
    long MessageId,
    string Caption,
    TelegramParseMode ParseMode,
    IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? Keyboard);

internal sealed record ChatActionCall(string Token, long ChatId, string Action);

internal sealed record AnsweredCallback(
    string Token,
    string CallbackQueryId,
    string? Text);

internal sealed record SetMyCommandsCall(
    string Token,
    IReadOnlyList<TelegramBotCommand> Commands);

internal sealed record SetMyDescriptionCall(string Token, string Description);

internal sealed record SetMyShortDescriptionCall(string Token, string ShortDescription);

internal sealed class FakeTelegramBotClient : ITelegramBotClient
{
    private readonly object _sync = new();
    private readonly List<string> _getMeTokens = [];
    private readonly List<GetUpdatesCall> _getUpdatesCalls = [];
    private readonly List<SentTelegramMessage> _sentMessages = [];
    private readonly List<SentTelegramPhoto> _sentPhotos = [];
    private readonly List<ChatActionCall> _chatActions = [];
    private readonly List<EditedTelegramMessage> _editedMessages = [];
    private readonly List<EditedTelegramMedia> _editedMedia = [];
    private readonly List<EditedTelegramCaption> _editedCaptions = [];
    private readonly List<AnsweredCallback> _answeredCallbacks = [];
    private readonly List<SetMyCommandsCall> _setMyCommandsCalls = [];
    private readonly List<SetMyDescriptionCall> _setMyDescriptionCalls = [];
    private readonly List<SetMyShortDescriptionCall> _setMyShortDescriptionCalls = [];
    private long _nextMessageId = 1;

    public Func<string, CancellationToken, Task<TelegramBotInfo>>? GetMeHandler { get; set; }

    public Func<string, long, int, CancellationToken, Task<IReadOnlyList<TelegramUpdate>>>? GetUpdatesHandler { get; set; }

    public Func<string, long, string, CancellationToken, Task<TelegramMessage>>? SendMessageHandler { get; set; }

    public Func<string, long, byte[], string, string?, CancellationToken, Task<TelegramMessage>>? SendPhotoHandler { get; set; }

    public Func<string, long, long, string, CancellationToken, Task<TelegramMessage>>? EditMessageTextHandler { get; set; }

    public Func<string, long, long, byte[], string, string, CancellationToken, Task<TelegramMessage>>? EditMessageMediaHandler { get; set; }

    public Func<string, long, long, string, CancellationToken, Task<TelegramMessage>>? EditMessageCaptionHandler { get; set; }

    public Func<string, long, string, CancellationToken, Task>? SendChatActionHandler { get; set; }

    public Func<string, string, string?, CancellationToken, Task>? AnswerCallbackQueryHandler { get; set; }

    public Func<string, IReadOnlyList<TelegramBotCommand>, CancellationToken, Task>? SetMyCommandsHandler { get; set; }

    public Func<string, string, CancellationToken, Task>? SetMyDescriptionHandler { get; set; }

    public Func<string, string, CancellationToken, Task>? SetMyShortDescriptionHandler { get; set; }

    public long NextMessageId
    {
        get
        {
            lock (_sync)
            {
                return _nextMessageId;
            }
        }
        set
        {
            if (value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            lock (_sync)
            {
                _nextMessageId = value;
            }
        }
    }

    public IReadOnlyList<string> GetMeTokens
    {
        get
        {
            lock (_sync)
            {
                return _getMeTokens.ToArray();
            }
        }
    }

    public IReadOnlyList<GetUpdatesCall> GetUpdatesCalls
    {
        get
        {
            lock (_sync)
            {
                return _getUpdatesCalls.ToArray();
            }
        }
    }

    public IReadOnlyList<SentTelegramMessage> SentMessages
    {
        get
        {
            lock (_sync)
            {
                return _sentMessages.ToArray();
            }
        }
    }

    public IReadOnlyList<SentTelegramPhoto> SentPhotos
    {
        get
        {
            lock (_sync)
            {
                return _sentPhotos.ToArray();
            }
        }
    }

    public IReadOnlyList<EditedTelegramMessage> EditedMessages
    {
        get
        {
            lock (_sync)
            {
                return _editedMessages.ToArray();
            }
        }
    }

    public IReadOnlyList<EditedTelegramMedia> EditedMedia
    {
        get
        {
            lock (_sync)
            {
                return _editedMedia.ToArray();
            }
        }
    }

    public IReadOnlyList<EditedTelegramCaption> EditedCaptions
    {
        get
        {
            lock (_sync)
            {
                return _editedCaptions.ToArray();
            }
        }
    }

    public IReadOnlyList<ChatActionCall> ChatActions
    {
        get
        {
            lock (_sync)
            {
                return _chatActions.ToArray();
            }
        }
    }

    public IReadOnlyList<AnsweredCallback> AnsweredCallbacks
    {
        get
        {
            lock (_sync)
            {
                return _answeredCallbacks.ToArray();
            }
        }
    }

    public IReadOnlyList<SetMyCommandsCall> SetMyCommandsCalls
    {
        get
        {
            lock (_sync)
            {
                return _setMyCommandsCalls.ToArray();
            }
        }
    }

    public IReadOnlyList<SetMyDescriptionCall> SetMyDescriptionCalls
    {
        get
        {
            lock (_sync)
            {
                return _setMyDescriptionCalls.ToArray();
            }
        }
    }

    public IReadOnlyList<SetMyShortDescriptionCall> SetMyShortDescriptionCalls
    {
        get
        {
            lock (_sync)
            {
                return _setMyShortDescriptionCalls.ToArray();
            }
        }
    }

    public Task<TelegramBotInfo> GetMeAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _getMeTokens.Add(token);
        }

        return GetMeHandler is not null
            ? GetMeHandler(token, cancellationToken)
            : Task.FromResult(new TelegramBotInfo
            {
                Id = 42,
                IsBot = true,
                FirstName = "TimeGuard",
                Username = "TimeGuardTestBot",
            });
    }

    public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
        string token,
        long offset,
        int timeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _getUpdatesCalls.Add(new GetUpdatesCall(token, offset, timeoutSeconds));
        }

        if (GetUpdatesHandler is not null)
        {
            return GetUpdatesHandler(token, offset, timeoutSeconds, cancellationToken);
        }

        return WaitForCancellationAsync(cancellationToken);
    }

    public async Task<TelegramMessage> SendMessageAsync(
        string token,
        long chatId,
        string text,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _sentMessages.Add(new SentTelegramMessage(token, chatId, text, parseMode, inlineKeyboard));
        }

        if (SendMessageHandler is not null)
        {
            return await SendMessageHandler(token, chatId, text, cancellationToken).ConfigureAwait(false);
        }

        long messageId;
        lock (_sync)
        {
            messageId = _nextMessageId++;
        }

        return new TelegramMessage
        {
            MessageId = messageId,
            Chat = new TelegramChat { Id = chatId },
            Text = text,
        };
    }

    public async Task<TelegramMessage> SendPhotoAsync(
        string token,
        long chatId,
        byte[] photo,
        string fileName = "photo.png",
        string? caption = null,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _sentPhotos.Add(new SentTelegramPhoto(
                token,
                chatId,
                photo,
                fileName,
                caption,
                parseMode,
                inlineKeyboard));
        }

        if (SendPhotoHandler is not null)
        {
            return await SendPhotoHandler(token, chatId, photo, fileName, caption, cancellationToken)
                .ConfigureAwait(false);
        }

        long messageId;
        lock (_sync)
        {
            messageId = _nextMessageId++;
        }

        return new TelegramMessage
        {
            MessageId = messageId,
            Chat = new TelegramChat { Id = chatId },
            Text = caption,
        };
    }

    public async Task SendChatActionAsync(
        string token,
        long chatId,
        string action = "typing",
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _chatActions.Add(new ChatActionCall(token, chatId, action));
        }

        if (SendChatActionHandler is not null)
        {
            await SendChatActionHandler(token, chatId, action, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<TelegramMessage> EditMessageTextAsync(
        string token,
        long chatId,
        long messageId,
        string text,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _editedMessages.Add(new EditedTelegramMessage(
                token,
                chatId,
                messageId,
                text,
                parseMode,
                inlineKeyboard));
        }

        if (EditMessageTextHandler is not null)
        {
            return await EditMessageTextHandler(token, chatId, messageId, text, cancellationToken)
                .ConfigureAwait(false);
        }

        return new TelegramMessage
        {
            MessageId = messageId,
            Chat = new TelegramChat { Id = chatId },
            Text = text,
        };
    }

    public async Task<TelegramMessage> EditMessageMediaAsync(
        string token,
        long chatId,
        long messageId,
        byte[] photo,
        string fileName,
        string caption,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _editedMedia.Add(new EditedTelegramMedia(
                token,
                chatId,
                messageId,
                photo,
                fileName,
                caption,
                parseMode,
                inlineKeyboard));
        }

        if (EditMessageMediaHandler is not null)
        {
            return await EditMessageMediaHandler(
                    token, chatId, messageId, photo, fileName, caption, cancellationToken)
                .ConfigureAwait(false);
        }

        return new TelegramMessage
        {
            MessageId = messageId,
            Chat = new TelegramChat { Id = chatId },
            Text = caption,
        };
    }

    public async Task<TelegramMessage> EditMessageCaptionAsync(
        string token,
        long chatId,
        long messageId,
        string caption,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _editedCaptions.Add(new EditedTelegramCaption(
                token,
                chatId,
                messageId,
                caption,
                parseMode,
                inlineKeyboard));
        }

        if (EditMessageCaptionHandler is not null)
        {
            return await EditMessageCaptionHandler(token, chatId, messageId, caption, cancellationToken)
                .ConfigureAwait(false);
        }

        return new TelegramMessage
        {
            MessageId = messageId,
            Chat = new TelegramChat { Id = chatId },
            Text = caption,
        };
    }

    public async Task AnswerCallbackQueryAsync(
        string token,
        string callbackQueryId,
        string? text = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _answeredCallbacks.Add(new AnsweredCallback(token, callbackQueryId, text));
        }

        if (AnswerCallbackQueryHandler is not null)
        {
            await AnswerCallbackQueryHandler(token, callbackQueryId, text, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task SetMyCommandsAsync(
        string token,
        IReadOnlyList<TelegramBotCommand> commands,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _setMyCommandsCalls.Add(new SetMyCommandsCall(token, commands.ToArray()));
        }

        if (SetMyCommandsHandler is not null)
        {
            await SetMyCommandsHandler(token, commands, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SetMyDescriptionAsync(
        string token,
        string description,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _setMyDescriptionCalls.Add(new SetMyDescriptionCall(token, description));
        }

        if (SetMyDescriptionHandler is not null)
        {
            await SetMyDescriptionHandler(token, description, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SetMyShortDescriptionAsync(
        string token,
        string shortDescription,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _setMyShortDescriptionCalls.Add(new SetMyShortDescriptionCall(token, shortDescription));
        }

        if (SetMyShortDescriptionHandler is not null)
        {
            await SetMyShortDescriptionHandler(token, shortDescription, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<IReadOnlyList<TelegramUpdate>> WaitForCancellationAsync(
        CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        return [];
    }
}

internal sealed class TelegramBotTestContext : IDisposable
{
    private readonly TempDirectory _temp = new();

    public TelegramBotTestContext(
        TelegramSettings? initialSettings = null,
        ExtraTimeRequestsData? initialRequests = null,
        TelegramOptions? options = null,
        IObservedApplicationStore? observedApplications = null)
    {
        Paths = new TimeGuardPaths(_temp.GetPath("data"));
        Directory.CreateDirectory(Paths.DataDirectory);
        Options = options ?? new TelegramOptions
        {
            LongPollTimeout = TimeSpan.FromSeconds(1),
            ErrorBackoff = TimeSpan.FromSeconds(1),
            MaxErrorBackoff = TimeSpan.FromSeconds(60),
            RequestTimeout = TimeSpan.FromSeconds(5),
        };
        SettingsStore = new TelegramSettingsStore(Paths);
        RequestsStore = new ExtraTimeRequestsStore(Paths);
        var settings = initialSettings ?? new TelegramSettings();
        var requests = initialRequests ?? new ExtraTimeRequestsData();
        settings.Validate();
        requests.Validate();
        SettingsStore.Save(settings);
        RequestsStore.Save(requests);
        Registry = new ExtraTimeRequestRegistry(RequestsStore);
        Service = new TelegramBotService(
            SettingsStore,
            Registry,
            Time,
            NullLogger<TelegramBotService>.Instance);
        Service.Initialize(settings, requests);
        RequestsService = new ExtraTimeRequestService(
            Service,
            Registry,
            RuntimeState,
            Client,
            Options,
            Time,
            RequestsLogger);
        CommandService = new TelegramBotCommandService(
            Service,
            RuntimeState,
            Registry,
            Time,
            observedApplications);
        Worker = new TelegramBotWorker(
            Service,
            Client,
            Options,
            Time,
            WorkerLogger,
            RequestsService,
            CommandService);
    }

    public TimeGuardPaths Paths { get; }

    public TelegramTestTimeProvider Time { get; } = new();

    public TelegramOptions Options { get; }

    public TelegramSettingsStore SettingsStore { get; }

    public ExtraTimeRequestsStore RequestsStore { get; }

    public ExtraTimeRequestRegistry Registry { get; }

    public TelegramBotService Service { get; }

    public FakeRuntimeState RuntimeState { get; } = new();

    public ExtraTimeRequestService RequestsService { get; }

    public TelegramBotCommandService CommandService { get; }

    public FakeTelegramBotClient Client { get; } = new();

    public RecordingLogger<TelegramBotWorker> WorkerLogger { get; } = new();

    public RecordingLogger<ExtraTimeRequestService> RequestsLogger { get; } = new();

    public TelegramBotWorker Worker { get; }

    public ExtraTimeRequestWorker CreateCleanupWorker() =>
        new(RequestsService, Options, Time, NullLogger<ExtraTimeRequestWorker>.Instance);

    public TelegramSettings LoadSettings() => SettingsStore.LoadOrCreate().Value;

    public ExtraTimeRequestsData LoadRequests() => RequestsStore.LoadOrCreate().Value;

    public async Task RunWorkerAsync(Func<Task> body)
    {
        await Worker.StartAsync(CancellationToken.None);
        try
        {
            await body();
        }
        finally
        {
            await Worker.StopAsync(CancellationToken.None);
        }
    }

    public async Task WaitUntilAsync(
        Func<bool> condition,
        string description,
        int timeoutMilliseconds = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException($"Не дождались условия: {description}");
            }

            await Task.Delay(10);
        }
    }

    public void Dispose() => _temp.Dispose();
}
