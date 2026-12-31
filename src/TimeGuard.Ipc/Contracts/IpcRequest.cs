using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Базовый тип запроса к службе. Команда передаётся JSON-дискриминатором "command".
/// Конкретные команды определяют требуемый уровень доступа.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "command")]
[JsonDerivedType(typeof(StatusRequest), "status")]
[JsonDerivedType(typeof(StatusSummaryRequest), "status-summary")]
[JsonDerivedType(typeof(SetLimitRequest), "set-limit")]
[JsonDerivedType(typeof(SetResetHourRequest), "set-reset-hour")]
[JsonDerivedType(typeof(AddRuleRequest), "add-rule")]
[JsonDerivedType(typeof(RemoveRuleRequest), "remove-rule")]
[JsonDerivedType(typeof(GrantExtraTimeRequest), "grant-extra-time")]
[JsonDerivedType(typeof(GrantBonusDayRequest), "grant-bonus-day")]
[JsonDerivedType(typeof(GrantControlPauseRequest), "grant-control-pause")]
[JsonDerivedType(typeof(CancelControlOverrideRequest), "cancel-control-override")]
[JsonDerivedType(typeof(SetPinRequest), "set-pin")]
[JsonDerivedType(typeof(AgentTelemetryRequest), "agent-telemetry")]
[JsonDerivedType(typeof(VerifyPinRequest), "verify-pin")]
[JsonDerivedType(typeof(StatisticsRequest), "statistics")]
[JsonDerivedType(typeof(ApplicationsRequest), "applications")]
[JsonDerivedType(typeof(SetWarningThresholdsRequest), "set-warning-thresholds")]
[JsonDerivedType(typeof(TelegramSettingsRequest), "telegram-settings")]
[JsonDerivedType(typeof(SetTelegramTokenRequest), "set-telegram-token")]
[JsonDerivedType(typeof(RemoveTelegramTokenRequest), "remove-telegram-token")]
[JsonDerivedType(typeof(CreateTelegramPairingCodeRequest), "create-telegram-pairing-code")]
[JsonDerivedType(typeof(UnlinkTelegramChatRequest), "unlink-telegram-chat")]
[JsonDerivedType(typeof(SetTelegramNotificationSettingsRequest), "set-telegram-notification-settings")]
[JsonDerivedType(typeof(SendTelegramTestMessageRequest), "send-telegram-test-message")]
[JsonDerivedType(typeof(RequestExtraTimeApprovalRequest), "request-extra-time-approval")]
[JsonDerivedType(typeof(ExtraTimeApprovalStatusRequest), "extra-time-approval-status")]
[JsonDerivedType(typeof(CancelExtraTimeApprovalRequest), "cancel-extra-time-approval")]
[JsonDerivedType(typeof(UpdateStatusRequest), "update-status")]
[JsonDerivedType(typeof(CheckForUpdatesRequest), "check-for-updates")]
[JsonDerivedType(typeof(SetUpdateAutoCheckRequest), "set-update-auto-check")]
public abstract record IpcRequest
{
    public int ProtocolVersion { get; init; } = IpcProtocol.Version;

    [JsonIgnore]
    public abstract IpcAccessLevel AccessLevel { get; }

    /// <summary>
    /// Нужно ли писать успешное выполнение в журнал уровня Information.
    /// Частые служебные сообщения (телеметрия агента) пишутся только в Debug.
    /// </summary>
    [JsonIgnore]
    public virtual bool LogSuccessfulExecution => true;
}
