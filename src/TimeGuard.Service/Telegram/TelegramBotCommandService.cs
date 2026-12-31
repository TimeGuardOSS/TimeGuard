using System.Globalization;
using System.Text;
using TimeGuard.Core;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Текстовые команды Telegram-бота в привязанном родительском чате и экраны,
/// переключаемые inline-кнопками: статус, сводка за сегодня, неделя и приложения.
/// Тексты размечены HTML (parse_mode=HTML), динамические значения экранируются.
/// Из чужих и непривязанных чатов команды и кнопки игнорируются; секреты не выводятся.
/// </summary>
internal sealed class TelegramBotCommandService
{
    private const int TopApplicationsCount = 5;
    private const int WeekApplicationsCount = 15;

    private static readonly DayOfWeek[] WeekDays =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday,
    ];

    private readonly TelegramBotService _botService;
    private readonly IRuntimeState _runtimeState;
    private readonly ExtraTimeRequestRegistry _requestRegistry;
    private readonly TimeProvider _timeProvider;
    private readonly IObservedApplicationStore? _observedApplications;

    private readonly record struct ForecastSummary(
        string ExhaustionLine,
        string? ComparisonLine,
        string CardExhaustionLine,
        string? CardComparisonLine);

    public TelegramBotCommandService(
        TelegramBotService botService,
        IRuntimeState runtimeState,
        ExtraTimeRequestRegistry requestRegistry,
        TimeProvider timeProvider,
        IObservedApplicationStore? observedApplications = null)
    {
        _botService = botService ?? throw new ArgumentNullException(nameof(botService));
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
        _requestRegistry = requestRegistry ?? throw new ArgumentNullException(nameof(requestRegistry));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _observedApplications = observedApplications;
    }

    /// <summary>
    /// Возвращает HTML-текст, inline-клавиатуру и необязательный график для команды
    /// из привязанного чата либо null, если сообщение не является известной командой
    /// или чат не привязан.
    /// </summary>
    public TelegramBotCommandReply? TryBuildReply(string token, long chatId, string? text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (chatId == 0 || !_botService.IsLinkedChatForToken(token, chatId))
        {
            return null;
        }

        if (!TryParseCommand(text, out var command))
        {
            return null;
        }

        return command switch
        {
            "/help" => new TelegramBotCommandReply(BuildHelp()),
            "/status" => BuildStatus(),
            "/today" => BuildToday(),
            "/week" => BuildWeek(),
            "/limits" => BuildLimits(),
            "/apps" => BuildApplications(),
            "/bonus" => HandleBonusCommand(token, chatId),
            "/pause" => HandlePauseCommand(token, chatId, text),
            "/resume" => HandleResumeCommand(token, chatId),
            _ => null,
        };
    }

    /// <summary>
    /// Строит экран для навигационной inline-кнопки. Возвращает null для чужого чата,
    /// устаревшего токена или неизвестного экрана.
    /// </summary>
    public TelegramBotCommandReply? TryBuildCallbackReply(
        string token,
        long chatId,
        TelegramBotView view)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (chatId == 0 || !_botService.IsLinkedChatForToken(token, chatId))
        {
            return null;
        }

        return BuildView(view);
    }

    internal static bool TryParseCommand(string? text, out string command)
    {
        command = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (!trimmed.StartsWith('/'))
        {
            return false;
        }

        var separatorIndex = trimmed.IndexOfAny([' ', '\t', '\r', '\n']);
        var token = separatorIndex >= 0 ? trimmed[..separatorIndex] : trimmed;
        var atIndex = token.IndexOf('@');
        if (atIndex >= 0)
        {
            token = token[..atIndex];
        }

        if (token.Length <= 1)
        {
            return false;
        }

        command = token.ToLowerInvariant();
        return true;
    }

    private static string BuildHelp()
    {
        return
            "⏰ <b>TimeGuard</b> — родительский контроль.\n\n" +
            "<b>Команды в привязанном чате:</b>\n" +
            "• /status — остаток, лимит, расход, прогноз и активная заявка\n" +
            "• /today — сводка за сегодня, прогноз и топ приложений\n" +
            "• /week — история за 7 дней, лимит и топ приложений\n" +
            "• /limits — лимиты по дням недели и время до сброса\n" +
            "• /apps — расход по приложениям с долями и процентами\n" +
            "• /bonus — безлимит на сегодня до часа сброса\n" +
            "• /pause &lt;часы&gt; — пауза контроля на 1–72 часа, /pause off — снять\n" +
            "• /resume — снять безлимит или паузу\n" +
            "• /help — эта справка\n\n" +
            "🔔 Когда ребёнок просит дополнительное время, сюда приходит сообщение с кнопками " +
            "«Одобрить» и «Отклонить». «Одобрить» начисляет время, «Отклонить» — нет.\n" +
            "👀 Чат наблюдателя получает уведомления и сводки, но не может одобрять заявки и менять контроль.\n" +
            "🔗 Привязка чата выполняется командой <code>/start &lt;код&gt;</code> из настроек TimeGuard.";
    }

    private TelegramBotCommandReply HandleBonusCommand(string token, long chatId)
    {
        if (!_botService.IsParentChatForToken(token, chatId))
        {
            return new TelegramBotCommandReply("⛔ Управлять контролем может только родительский чат.");
        }

        var status = _runtimeState.GrantBonusDay();
        return new TelegramBotCommandReply(
            "🎁 <b>Безлимит на сегодня включён.</b>\n\n" +
            "Дневной лимит не будет ограничивать до " +
            TelegramMessageFormatter.Escape(FormatLocalDateTime(status.ControlOverrideExpiresLocal)) +
            ". Запрещённые приложения остаются запрещёнными.");
    }

    private TelegramBotCommandReply HandlePauseCommand(string token, long chatId, string? text)
    {
        if (!_botService.IsParentChatForToken(token, chatId))
        {
            return new TelegramBotCommandReply("⛔ Управлять контролем может только родительский чат.");
        }

        var argument = GetCommandArgument(text);
        if (argument.Length == 0)
        {
            return new TelegramBotCommandReply(
                "⏸ <b>Пауза контроля</b>\n\n" +
                "Использование: <code>/pause &lt;часы&gt;</code> (от 1 до " +
                ControlOverrideRules.MaxPauseHours.ToString(CultureInfo.InvariantCulture) +
                ") или <code>/pause off</code>, чтобы снять паузу.");
        }

        if (argument.Equals("off", StringComparison.OrdinalIgnoreCase)
            || argument.Equals("stop", StringComparison.OrdinalIgnoreCase)
            || argument.Equals("выкл", StringComparison.OrdinalIgnoreCase))
        {
            var current = _runtimeState.GetStatus();
            if (!current.IsControlPaused)
            {
                return new TelegramBotCommandReply(current.IsBonusDay
                    ? "Сейчас действует безлимит на сегодня. Снять его можно командой /resume."
                    : "Пауза контроля не активна.");
            }

            _runtimeState.CancelControlOverride();
            return new TelegramBotCommandReply("▶️ Пауза контроля снята, ограничения снова действуют.");
        }

        if (!int.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            || hours < 1
            || hours > ControlOverrideRules.MaxPauseHours)
        {
            return new TelegramBotCommandReply(
                "Укажите число часов от 1 до " +
                ControlOverrideRules.MaxPauseHours.ToString(CultureInfo.InvariantCulture) +
                ": например, <code>/pause 3</code>.");
        }

        var status = _runtimeState.GrantControlPause(TimeSpan.FromHours(hours));
        return new TelegramBotCommandReply(
            "⏸ <b>Контроль приостановлен на " +
            hours.ToString(CultureInfo.InvariantCulture) +
            " ч.</b>\n\n" +
            "До " +
            TelegramMessageFormatter.Escape(FormatLocalDateTime(status.ControlOverrideExpiresLocal)) +
            " время не расходуется, ограничения и запреты приложений не применяются.");
    }

    private TelegramBotCommandReply HandleResumeCommand(string token, long chatId)
    {
        if (!_botService.IsParentChatForToken(token, chatId))
        {
            return new TelegramBotCommandReply("⛔ Управлять контролем может только родительский чат.");
        }

        var current = _runtimeState.GetStatus();
        if (!current.HasControlOverride)
        {
            return new TelegramBotCommandReply("Активных послаблений контроля нет.");
        }

        _runtimeState.CancelControlOverride();
        return new TelegramBotCommandReply("▶️ Послабление контроля снято, обычные правила снова действуют.");
    }

    private static string GetCommandArgument(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();
        var separatorIndex = trimmed.IndexOfAny([' ', '\t', '\r', '\n']);
        return separatorIndex < 0 ? string.Empty : trimmed[(separatorIndex + 1)..].Trim();
    }

    private string FormatLocalDateTime(DateTime? local) =>
        local is { } value
            ? value.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)
            : "конца дня";

    private TelegramBotCommandReply? BuildView(TelegramBotView view) => view switch
    {
        TelegramBotView.Status => BuildStatus(),
        TelegramBotView.Today => BuildToday(),
        TelegramBotView.Week => BuildWeek(),
        TelegramBotView.Applications => BuildApplications(),
        _ => null,
    };

    private TelegramBotCommandReply BuildStatus()
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var status = _runtimeState.GetStatus();
        var active = _requestRegistry.GetActiveRequests(nowUtc);
        var builder = new StringBuilder();
        builder.AppendLine("📊 <b>Статус TimeGuard</b>");
        builder.Append("📅 Логический день: ")
            .AppendLine(TelegramMessageFormatter.Escape(LogicalDay.FormatKey(status.LogicalDay)));
        builder.AppendLine();

        TelegramMessageFormatter.AppendRemainingSummary(
            builder,
            status,
            _runtimeState.ResetHour,
            nowUtc,
            _timeProvider.LocalTimeZone);
        AppendLimitSummary(builder, status);
        AppendOverrideSummary(builder, status);
        builder.Append(status.IsExhausted ? "🚫" : "✅")
            .Append(" Лимит исчерпан: ")
            .AppendLine(status.IsExhausted ? "да" : "нет");
        if (status.ClockRollbackDetected)
        {
            builder.AppendLine("⚠️ Обнаружен откат системных часов.");
        }

        var forecast = BuildForecastSummary(status, nowUtc);
        AppendForecastLines(builder, forecast);
        builder.AppendLine();
        AppendActiveRequests(builder, active, nowUtc);
        var activeDescriptions = active
            .Select(entry => $"+{entry.Request.Minutes} мин до {FormatLocalTime(entry.Request.ExpiresAtUtc)}")
            .ToList();
        var chart = TryRenderChart(() => TelegramStatsChartRenderer.RenderStatus(
            status,
            activeDescriptions,
            forecast.CardExhaustionLine,
            forecast.CardComparisonLine));
        return new TelegramBotCommandReply(
            builder.ToString().TrimEnd(),
            chart,
            chart is null ? null : "timeguard-status.png",
            BuildViewKeyboard(TelegramBotView.Status));
    }

    private TelegramBotCommandReply BuildToday()
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var status = _runtimeState.GetStatus();
        var builder = new StringBuilder();
        builder.Append("📅 <b>Сводка за ")
            .Append(TelegramMessageFormatter.Escape(LogicalDay.FormatKey(status.LogicalDay)))
            .AppendLine("</b>");
        builder.AppendLine();

        TelegramMessageFormatter.AppendRemainingSummary(
            builder,
            status,
            _runtimeState.ResetHour,
            nowUtc,
            _timeProvider.LocalTimeZone);
        AppendLimitSummary(builder, status);
        AppendOverrideSummary(builder, status);
        var forecast = BuildForecastSummary(status, nowUtc);
        AppendForecastLines(builder, forecast);

        var inheritedHelpers = GetInheritedHelperPaths();
        var visibleSpentByApp = status.SpentByAppMs
            .Where(pair => !inheritedHelpers.Contains(pair.Key))
            .ToList();
        var topApplications = visibleSpentByApp
            .Where(pair => pair.Value > 0)
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(TopApplicationsCount)
            .Select(pair => (Name: GetApplicationName(pair.Key), SpentMs: pair.Value))
            .ToList();
        builder.AppendLine();
        if (topApplications.Count == 0)
        {
            builder.Append("📭 Расхода по приложениям пока нет.");
        }
        else
        {
            var totalSpentMs = visibleSpentByApp
                .Where(pair => pair.Value > 0)
                .Sum(pair => Math.Max(0L, pair.Value));
            builder.AppendLine("🏆 <b>Топ приложений:</b>");
            for (var index = 0; index < topApplications.Count; index++)
            {
                var item = topApplications[index];
                builder.Append(index + 1)
                    .Append(". ")
                    .Append(TelegramMessageFormatter.Escape(item.Name))
                    .Append(" — ")
                    .Append(TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(item.SpentMs)));
                if (totalSpentMs > 0)
                {
                    builder.Append(" · ")
                        .Append(FormatPercent(item.SpentMs, totalSpentMs))
                        .Append('%');
                }

                builder.AppendLine();
            }
        }

        var chart = TryRenderChart(() => TelegramStatsChartRenderer.RenderToday(
            status,
            topApplications,
            forecast.CardExhaustionLine,
            forecast.CardComparisonLine));
        return new TelegramBotCommandReply(
            builder.ToString().TrimEnd(),
            chart,
            chart is null ? null : "timeguard-today.png",
            BuildViewKeyboard(TelegramBotView.Today));
    }

    private TelegramBotCommandReply BuildWeek()
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var status = _runtimeState.GetStatus();
        var forecast = BuildForecastSummary(status, nowUtc);
        var days = _runtimeState.GetUsageStatistics(UsageStatistics.DefaultDays).Days;
        var totalSpentMs = days.Sum(day => Math.Max(0L, day.SpentMs));
        var totalLimitMs = days.Sum(day => Math.Max(0L, day.LimitMs));
        var averageMs = days.Count > 0 ? totalSpentMs / (double)days.Count : 0;
        var averageLimitMs = days.Count > 0 ? totalLimitMs / (double)days.Count : 0;
        var usedPercent = FormatPercent(totalSpentMs, totalLimitMs);
        var averageUsedPercent = averageLimitMs > 0
            ? (int)Math.Clamp(
                Math.Round(averageMs / averageLimitMs * 100, MidpointRounding.AwayFromZero),
                0,
                100)
            : 0;

        var builder = new StringBuilder();
        builder.AppendLine("🗓 <b>Сводка за неделю</b>");
        AppendPeriodLine(builder, days);
        builder.AppendLine();

        builder.Append("📊 Израсходовано: ")
            .AppendLine(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(totalSpentMs))));
        builder.Append("🎯 Лимит за неделю: ")
            .AppendLine(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(totalLimitMs))));
        builder.Append("📈 Использовано от лимита: ")
            .Append(usedPercent)
            .AppendLine("%");
        if (days.Count > 0)
        {
            builder.Append("⏳ В среднем за день: ")
                .Append(TelegramMessageFormatter.Escape(
                    TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(averageMs))))
                .Append(" из ")
                .Append(TelegramMessageFormatter.Escape(
                    TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(averageLimitMs))))
                .Append(" · ")
                .Append(averageUsedPercent)
                .AppendLine("% лимита");
        }

        builder.AppendLine();
        builder.AppendLine("📅 <b>По дням:</b>");
        foreach (var day in days)
        {
            var spent = TimeSpan.FromMilliseconds(Math.Max(0L, day.SpentMs));
            var limit = TimeSpan.FromMilliseconds(Math.Max(0L, day.LimitMs));
            var percent = TelegramMessageFormatter.GetRemainingPercent(day.LimitMs, day.RemainingMs);
            var ratio = TelegramMessageFormatter.GetRemainingRatio(day.LimitMs, day.RemainingMs);
            builder.Append("• ")
                .Append(day.LogicalDay.ToString("dd.MM", CultureInfo.InvariantCulture));
            if (day.IsToday)
            {
                builder.Append(" (сегодня)");
            }

            if (day.BonusDay)
            {
                builder.Append(" · безлимит");
            }

            if (day.PausedMs > 0)
            {
                builder.Append(" · пауза ")
                    .Append(TelegramMessageFormatter.Escape(
                        TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(day.PausedMs))));
            }

            builder.Append(": ")
                .Append(TelegramMessageFormatter.Escape(TelegramMessageFormatter.FormatDuration(spent)))
                .Append(" из ")
                .Append(TelegramMessageFormatter.Escape(TelegramMessageFormatter.FormatDuration(limit)))
                .Append(" · осталось ")
                .Append(percent)
                .Append("% ")
                .AppendLine(TelegramMessageFormatter.FormatProgressBar(ratio));
        }

        var weekApplications = AggregateApplications(days, GetInheritedHelperPaths());
        builder.AppendLine();
        if (weekApplications.Count == 0)
        {
            builder.Append("📭 Расхода по приложениям за неделю нет.");
        }
        else
        {
            var applicationsTotalMs = weekApplications.Sum(item => Math.Max(0L, item.SpentMs));
            builder.AppendLine("🏆 <b>Топ приложений за неделю:</b>");
            for (var index = 0; index < Math.Min(weekApplications.Count, TopApplicationsCount); index++)
            {
                var item = weekApplications[index];
                builder.Append(index + 1)
                    .Append(". ")
                    .Append(TelegramMessageFormatter.Escape(item.Name))
                    .Append(" — ")
                    .Append(TelegramMessageFormatter.FormatDuration(
                        TimeSpan.FromMilliseconds(item.SpentMs)));
                if (applicationsTotalMs > 0)
                {
                    builder.Append(" · ")
                        .Append(FormatPercent(item.SpentMs, applicationsTotalMs))
                        .Append('%');
                }

                builder.AppendLine();
            }
        }

        var chart = TryRenderChart(() => TelegramStatsChartRenderer.RenderWeek(
            days,
            forecast.CardExhaustionLine,
            forecast.CardComparisonLine));
        return new TelegramBotCommandReply(
            builder.ToString().TrimEnd(),
            chart,
            chart is null ? null : "timeguard-week.png",
            BuildViewKeyboard(TelegramBotView.Week));
    }

    private TelegramBotCommandReply BuildLimits()
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var settings = _runtimeState.GetSettingsSnapshot();
        var builder = new StringBuilder();
        builder.AppendLine("🎯 <b>Лимиты TimeGuard</b>");
        builder.AppendLine();
        builder.AppendLine("<b>Лимиты по дням недели:</b>");
        foreach (var day in WeekDays)
        {
            builder.Append("• ")
                .Append(FormatDayName(day))
                .Append(": ")
                .AppendLine(TelegramMessageFormatter.Escape(
                    TelegramMessageFormatter.FormatDuration(settings.GetLimit(day))));
        }

        builder.AppendLine();
        builder.Append("⏰ Час сброса: ")
            .AppendLine(settings.ResetHour.ToString("00", CultureInfo.InvariantCulture) + ":00");
        builder.Append("⌛ До сброса: ")
            .AppendLine(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatUntilReset(
                    settings.ResetHour,
                    nowUtc,
                    _timeProvider.LocalTimeZone)));
        return new TelegramBotCommandReply(builder.ToString().TrimEnd());
    }

    private TelegramBotCommandReply BuildApplications()
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var status = _runtimeState.GetStatus();
        var forecast = BuildForecastSummary(status, nowUtc);
        var days = _runtimeState.GetUsageStatistics(UsageStatistics.DefaultDays).Days;
        var ordered = AggregateApplications(days, GetInheritedHelperPaths());
        var builder = new StringBuilder();
        builder.AppendLine("📱 <b>Приложения за 7 дней</b>");
        AppendPeriodLine(builder, days);
        builder.AppendLine();

        if (ordered.Count == 0)
        {
            builder.Append("📭 Расхода по приложениям за 7 дней пока нет.");
        }
        else
        {
            var totalMs = ordered.Sum(item => Math.Max(0L, item.SpentMs));
            builder.Append("📊 Всего: ")
                .AppendLine(TelegramMessageFormatter.Escape(
                    TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(totalMs))));
            builder.AppendLine();
            builder.AppendLine("🏆 <b>Приложения:</b>");
            for (var index = 0; index < Math.Min(ordered.Count, WeekApplicationsCount); index++)
            {
                var item = ordered[index];
                builder.Append(index + 1)
                    .Append(". ")
                    .Append(TelegramMessageFormatter.Escape(item.Name))
                    .Append(" — ")
                    .Append(TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(item.SpentMs)));
                if (totalMs > 0)
                {
                    builder.Append(" · ")
                        .Append(FormatPercent(item.SpentMs, totalMs))
                        .Append('%');
                }

                builder.AppendLine();
            }

            var remaining = ordered.Count - WeekApplicationsCount;
            if (remaining > 0)
            {
                builder.Append("… и ещё ")
                    .Append(remaining)
                    .Append(" приложений.");
            }
        }

        var chart = TryRenderChart(() => TelegramStatsChartRenderer.RenderApplications(
            ordered,
            forecast.CardExhaustionLine,
            forecast.CardComparisonLine));
        return new TelegramBotCommandReply(
            builder.ToString().TrimEnd(),
            chart,
            chart is null ? null : "timeguard-applications.png",
            BuildViewKeyboard(TelegramBotView.Applications));
    }

    private static IReadOnlyList<IReadOnlyList<TelegramInlineButton>> BuildViewKeyboard(
        TelegramBotView currentView)
    {
        return
        [
            [
                new TelegramInlineButton("Обновить", TelegramBotCallbackData.ForView(currentView)),
                new TelegramInlineButton("Сегодня", TelegramBotCallbackData.ForView(TelegramBotView.Today)),
            ],
            [
                new TelegramInlineButton("Неделя", TelegramBotCallbackData.ForView(TelegramBotView.Week)),
                new TelegramInlineButton("Приложения", TelegramBotCallbackData.ForView(TelegramBotView.Applications)),
            ],
        ];
    }

    private ForecastSummary BuildForecastSummary(
        TimeGuardStatus status,
        DateTimeOffset nowUtc)
    {
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, _timeProvider.LocalTimeZone).DateTime;
        var forecast = UsageForecastCalculator.ForecastExhaustion(
            status,
            localNow,
            _runtimeState.ResetHour);
        string exhaustionLine;
        string cardExhaustionLine;
        if (status.IsBonusDay)
        {
            exhaustionLine = $"Действует безлимит на сегодня до {FormatLocalDateTime(status.ControlOverrideExpiresLocal)}.";
            cardExhaustionLine = "Безлимит на сегодня";
        }
        else if (status.IsControlPaused)
        {
            exhaustionLine = $"Контроль на паузе до {FormatLocalDateTime(status.ControlOverrideExpiresLocal)}.";
            cardExhaustionLine = "Контроль на паузе";
        }
        else if (forecast.IsAlreadyExhausted)
        {
            exhaustionLine = "Лимит уже исчерпан.";
            cardExhaustionLine = "Лимит уже исчерпан";
        }
        else if (forecast.HasForecast && forecast.EstimatedExhaustionLocal is { } estimated)
        {
            var time = estimated.ToString("HH:mm", CultureInfo.InvariantCulture);
            exhaustionLine = $"При текущем темпе остаток закончится примерно в {time}.";
            cardExhaustionLine = $"Остаток закончится ~{time}";
        }
        else if (forecast.HasEstimate)
        {
            exhaustionLine = "При текущем темпе лимит не закончится до сброса.";
            cardExhaustionLine = "Лимит не закончится до сброса";
        }
        else if (status.Spent > TimeSpan.Zero)
        {
            exhaustionLine = "При текущем темпе: пока недостаточно данных для прогноза.";
            cardExhaustionLine = "Пока мало данных для прогноза";
        }
        else
        {
            exhaustionLine = "При текущем темпе: расход ещё не начался.";
            cardExhaustionLine = "Расход ещё не начался";
        }

        var statistics = _runtimeState.GetUsageStatistics(UsageHistory.RetentionDays + 1);
        var comparison = UsageForecastCalculator.CompareTodayToAverage(statistics);
        string? comparisonLine = null;
        string? cardComparisonLine = null;
        if (comparison is not null)
        {
            var differenceMinutes = (int)Math.Round(
                comparison.Difference.TotalMinutes,
                MidpointRounding.AwayFromZero);
            var average = TelegramMessageFormatter.FormatDuration(
                comparison.AverageCompletedDaySpent);
            comparisonLine = differenceMinutes == 0
                ? $"Сегодня примерно как в среднем за день ({average})."
                : $"Сегодня на {Math.Abs(differenceMinutes)} мин " +
                  $"{(differenceMinutes > 0 ? "больше" : "меньше")}, чем в среднем ({average}).";
            cardComparisonLine = differenceMinutes == 0
                ? $"Сегодня как в среднем ({average})"
                : $"Сегодня на {Math.Abs(differenceMinutes)} мин " +
                  $"{(differenceMinutes > 0 ? "больше" : "меньше")} среднего";
        }

        return new ForecastSummary(
            exhaustionLine,
            comparisonLine,
            cardExhaustionLine,
            cardComparisonLine);
    }

    private static void AppendForecastLines(StringBuilder builder, ForecastSummary forecast)
    {
        builder.Append("🔮 ").AppendLine(forecast.ExhaustionLine);
        if (forecast.ComparisonLine is not null)
        {
            builder.Append("📊 ").AppendLine(forecast.ComparisonLine);
        }
    }

    private HashSet<string> GetInheritedHelperPaths()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_observedApplications is null)
        {
            return paths;
        }

        foreach (var application in _observedApplications.GetSnapshot())
        {
            if (application.IsRunning && !string.IsNullOrWhiteSpace(application.InheritedFromPath))
            {
                paths.Add(application.Path);
            }
        }

        return paths;
    }

    private static List<(string Name, long SpentMs)> AggregateApplications(
        IReadOnlyList<UsageDaySummary> days,
        IReadOnlySet<string>? hiddenPaths = null)
    {
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var day in days)
        {
            foreach (var pair in day.SpentByAppMs)
            {
                if (pair.Value <= 0 || hiddenPaths?.Contains(pair.Key) == true)
                {
                    continue;
                }

                totals[pair.Key] = totals.TryGetValue(pair.Key, out var current)
                    ? current + pair.Value
                    : pair.Value;
            }
        }

        return totals
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => GetApplicationName(pair.Key), StringComparer.OrdinalIgnoreCase)
            .Select(pair => (Name: GetApplicationName(pair.Key), SpentMs: pair.Value))
            .ToList();
    }

    private static string FormatDayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Понедельник",
        DayOfWeek.Tuesday => "Вторник",
        DayOfWeek.Wednesday => "Среда",
        DayOfWeek.Thursday => "Четверг",
        DayOfWeek.Friday => "Пятница",
        DayOfWeek.Saturday => "Суббота",
        DayOfWeek.Sunday => "Воскресенье",
        _ => day.ToString(),
    };

    private static void AppendPeriodLine(StringBuilder builder, IReadOnlyList<UsageDaySummary> days)
    {
        if (days.Count == 0)
        {
            return;
        }

        builder.Append("📅 ")
            .Append(TelegramMessageFormatter.Escape(LogicalDay.FormatKey(days[0].LogicalDay)))
            .Append(" — ")
            .AppendLine(TelegramMessageFormatter.Escape(LogicalDay.FormatKey(days[^1].LogicalDay)));
    }

    private static void AppendLimitSummary(StringBuilder builder, TimeGuardStatus status)
    {
        builder.Append("🎯 Лимит: ")
            .Append(TelegramMessageFormatter.Escape(TelegramMessageFormatter.FormatDuration(status.Limit)))
            .Append(" · Израсходовано: ")
            .AppendLine(TelegramMessageFormatter.Escape(TelegramMessageFormatter.FormatDuration(status.Spent)));
        if (status.Bonus > TimeSpan.Zero)
        {
            builder.Append("🎁 Бонус: +")
                .AppendLine(TelegramMessageFormatter.Escape(TelegramMessageFormatter.FormatDuration(status.Bonus)));
        }
    }

    private static void AppendOverrideSummary(StringBuilder builder, TimeGuardStatus status)
    {
        if (status.IsBonusDay)
        {
            builder.Append("🎁 Безлимит на сегодня до ")
                .AppendLine(status.ControlOverrideExpiresLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "сброса");
        }
        else if (status.IsControlPaused)
        {
            builder.Append("⏸ Пауза контроля до ")
                .AppendLine(status.ControlOverrideExpiresLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "сброса");
        }

        if (status.Paused > TimeSpan.Zero)
        {
            builder.Append("⏸ Пауза за день: ")
                .AppendLine(TelegramMessageFormatter.Escape(
                    TelegramMessageFormatter.FormatDuration(status.Paused)));
        }
    }

    private static byte[]? TryRenderChart(Func<byte[]> render)
    {
        try
        {
            return render();
        }
        catch (Exception ex)
        {
            // Текстовая сводка важнее графика: при сбое GDI+ команда всё равно ответит текстом.
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: не удалось построить график статистики: {ex.Message}");
            return null;
        }
    }

    private void AppendActiveRequests(
        StringBuilder builder,
        IReadOnlyList<ExtraTimeRequestEntry> active,
        DateTimeOffset nowUtc)
    {
        if (active.Count == 0)
        {
            builder.Append("📝 Активная заявка: нет.");
            return;
        }

        builder.Append("📝 Активная заявка: да (")
            .Append(active.Count)
            .AppendLine(").");
        foreach (var entry in active)
        {
            builder.Append("• +")
                .Append(entry.Request.Minutes)
                .Append(" мин · действует до ")
                .Append(FormatLocalTime(entry.Request.ExpiresAtUtc))
                .Append(" (")
                .Append(TelegramMessageFormatter.FormatRelativeTime(entry.Request.ExpiresAtUtc, nowUtc))
                .AppendLine(")");
        }
    }

    private string FormatLocalTime(DateTimeOffset utc) =>
        TimeZoneInfo.ConvertTime(utc, _timeProvider.LocalTimeZone)
            .ToString("HH:mm", CultureInfo.InvariantCulture);

    private static int FormatPercent(long valueMs, long totalMs)
    {
        if (totalMs <= 0)
        {
            return 0;
        }

        var percent = Math.Round(valueMs / (double)totalMs * 100, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(percent, 0, 100);
    }

    private static string GetApplicationName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "Неизвестное приложение";
        }

        var trimmed = path.Trim();
        var separatorIndex = trimmed.LastIndexOfAny(['\\', '/']);
        var name = separatorIndex >= 0 ? trimmed[(separatorIndex + 1)..] : trimmed;
        return string.IsNullOrWhiteSpace(name) ? "Неизвестное приложение" : name;
    }
}
