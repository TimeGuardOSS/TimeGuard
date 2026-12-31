using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Runtime;
using TimeGuard.Service.Security;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Собирает IPC-снимок из применённых настроек и рантайм-состояния. Наружу отдаются
/// только копии: изменения снимка не влияют на службу.
/// </summary>
public sealed class IpcStatusProvider : IIpcStatusProvider
{
    private readonly ISettingsService _settingsService;
    private readonly IRuntimeState _runtimeState;
    private readonly IPinService _pinService;
    private readonly ITelegramBotService _telegramBotService;

    public IpcStatusProvider(
        ISettingsService settingsService,
        IRuntimeState runtimeState,
        IPinService pinService,
        ITelegramBotService telegramBotService)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(runtimeState);
        ArgumentNullException.ThrowIfNull(pinService);
        ArgumentNullException.ThrowIfNull(telegramBotService);

        _settingsService = settingsService;
        _runtimeState = runtimeState;
        _pinService = pinService;
        _telegramBotService = telegramBotService;
    }

    public IpcStatusSnapshot Build()
    {
        var settings = _settingsService.GetSnapshot();
        var status = _runtimeState.GetStatus();
        // GetStatus уже отдаёт свежую копию разбивки по приложениям, поэтому
        // повторно копируем словарь только если реализация вернула другой тип.
        var spentByAppMs = status.SpentByAppMs is Dictionary<string, long> snapshot
            ? snapshot
            : new Dictionary<string, long>(status.SpentByAppMs, StringComparer.Ordinal);

        return new IpcStatusSnapshot
        {
            Settings = new IpcSettingsSnapshot
            {
                ResetHour = settings.ResetHour,
                SystemRoot = settings.SystemRoot,
                DailyLimitMinutes = settings.DailyLimitMinutes.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value),
                AppRules = settings.AppRules
                    .Select(rule => new IpcRuleSnapshot
                    {
                        Path = rule.Path,
                        Sha256 = rule.Sha256,
                        Status = rule.Status,
                        ChildInheritance = rule.ChildInheritance,
                    })
                    .ToList(),
                WarningThresholdMinutes = settings.WarningThresholdMinutes is null
                    ? []
                    : [.. settings.WarningThresholdMinutes],
                HasPin = _pinService.IsPinSet,
            },
            Accounting = new IpcAccountingSnapshot
            {
                LogicalDay = LogicalDay.FormatKey(status.LogicalDay),
                LimitMs = UsageLedger.ToMilliseconds(status.Limit),
                BonusMs = UsageLedger.ToMilliseconds(status.Bonus),
                SpentMs = UsageLedger.ToMilliseconds(status.Spent),
                RemainingMs = UsageLedger.ToMilliseconds(status.Remaining),
                IsExhausted = status.IsExhausted,
                ClockRollbackDetected = status.ClockRollbackDetected,
                SpentByAppMs = spentByAppMs,
                ControlOverride = status.ControlOverride,
                ControlOverrideExpiresLocal = status.ControlOverrideExpiresLocal,
                PausedMs = UsageLedger.ToMilliseconds(status.Paused),
            },
        };
    }

    public IpcStatusSummarySnapshot BuildSummary()
    {
        var status = _runtimeState.GetStatus();
        return new IpcStatusSummarySnapshot
        {
            Accounting = new IpcAccountingSummarySnapshot
            {
                LogicalDay = LogicalDay.FormatKey(status.LogicalDay),
                LimitMs = UsageLedger.ToMilliseconds(status.Limit),
                BonusMs = UsageLedger.ToMilliseconds(status.Bonus),
                SpentMs = UsageLedger.ToMilliseconds(status.Spent),
                RemainingMs = UsageLedger.ToMilliseconds(status.Remaining),
                IsExhausted = status.IsExhausted,
                ControlOverride = status.ControlOverride,
                ControlOverrideExpiresLocal = status.ControlOverrideExpiresLocal,
            },
            WarningThresholdMinutes = [.. _settingsService.GetWarningThresholds()],
            TelegramApprovalAvailable = _telegramBotService.IsApprovalAvailable,
        };
    }
}
