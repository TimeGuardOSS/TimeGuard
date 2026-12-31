using TimeGuard.Agent;
using TimeGuard.App.Core.Formatting;
using TimeGuard.Core;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Чистое форматирование подписей статуса агента для трея и главного окна.
/// Отделено от ViewModel, чтобы тексты и расчёт процента проверялись отдельно.
/// </summary>
internal static class AgentStatusPresenter
{
    public static string FormatSessionTitle(AgentSessionInfo session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return string.IsNullOrWhiteSpace(session.UserName)
            ? $"Сеанс {session.SessionId}"
            : $"{session.UserName} · сеанс {session.SessionId}";
    }

    public static string FormatRoleText(bool isAdministrator) =>
        isAdministrator ? "Родитель-администратор" : "Ребёнок";

    public static string FormatRemainingText(bool hasStatus, TimeSpan remaining) =>
        hasStatus ? AgentFormatting.FormatDuration(remaining) : "—";

    public static string FormatLimitText(bool hasStatus, TimeSpan limit) =>
        hasStatus ? AgentFormatting.FormatDuration(limit) : "—";

    public static string FormatSpentText(bool hasStatus, TimeSpan spent) =>
        hasStatus ? AgentFormatting.FormatDuration(spent) : "—";

    public static string FormatBonusText(bool hasStatus, TimeSpan bonus) =>
        hasStatus && bonus > TimeSpan.Zero
            ? $"+{AgentFormatting.FormatDuration(bonus)}"
            : string.Empty;

    /// <summary>Бонус для карточки «Обзора»: например, «+15 мин» или «0 мин».</summary>
    public static string FormatBonusDisplayText(bool hasStatus, TimeSpan bonus)
    {
        if (!hasStatus)
        {
            return "—";
        }

        return bonus > TimeSpan.Zero
            ? $"+{AgentFormatting.FormatDuration(bonus)}"
            : "0 мин";
    }

    public static string FormatLogicalDayText(bool hasStatus, string? logicalDay) =>
        hasStatus && !string.IsNullOrWhiteSpace(logicalDay)
            ? $"Логический день: {AgentFormatting.FormatLogicalDay(logicalDay)}"
            : string.Empty;

    public static string FormatStatusSummary(
        bool hasStatus,
        bool isExhausted,
        string remainingText,
        ControlOverrideKind controlOverride = ControlOverrideKind.None,
        DateTime? controlOverrideExpiresLocal = null)
    {
        if (!hasStatus)
        {
            return "Ожидание данных службы…";
        }

        var until = controlOverrideExpiresLocal is { } expires
            ? $" до {expires:HH:mm}"
            : string.Empty;
        if (controlOverride == ControlOverrideKind.BonusDay)
        {
            return $"Безлимит на сегодня{until} — лимит не ограничивает";
        }

        if (controlOverride == ControlOverrideKind.Pause)
        {
            return $"Контроль на паузе{until} — время не расходуется";
        }

        return isExhausted
            ? "Время вышло — лимит на сегодня исчерпан"
            : $"Осталось {remainingText}";
    }

    public static double CalculateRemainingPercent(
        bool hasStatus,
        TimeSpan limit,
        TimeSpan remaining)
    {
        if (!hasStatus || limit <= TimeSpan.Zero)
        {
            return 0;
        }

        var percent = remaining.TotalMilliseconds / limit.TotalMilliseconds * 100;
        return Math.Clamp(percent, 0, 100);
    }
}
