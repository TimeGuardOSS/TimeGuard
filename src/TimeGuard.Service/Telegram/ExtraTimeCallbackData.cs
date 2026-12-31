using System.Globalization;
using TimeGuard.Core;

namespace TimeGuard.Service.Telegram;

/// <summary>Действие кнопки карточки заявки на дополнительное время.</summary>
internal enum ExtraTimeCallbackAction
{
    Approve = 0,
    Deny = 1,
    Other = 2,
}

/// <summary>Разобранные данные кнопки заявки: идентификатор, действие и минуты для одобрения.</summary>
internal readonly record struct ExtraTimeCallbackRequest(
    string RequestId,
    ExtraTimeCallbackAction Action,
    int? Minutes);

/// <summary>
/// Формат callback_data кнопок заявки: «Одобрить +N», быстрые «+15/+30/+60»,
/// «Другое» и «Отклонить». Данные не содержат SID и укладываются в лимит Telegram 64 байта.
/// </summary>
internal static class ExtraTimeCallbackData
{
    private const string ApprovePrefix = "tgreq:approve:";
    private const string DenyPrefix = "tgreq:deny:";
    private const string OtherPrefix = "tgreq:other:";

    public static string ForApprove(string requestId) => ApprovePrefix + requestId;

    public static string ForApprove(string requestId, int minutes)
    {
        ExtraTimeRequestRules.ValidateMinutes(minutes);
        return ApprovePrefix
            + minutes.ToString(CultureInfo.InvariantCulture)
            + ":"
            + requestId;
    }

    public static string ForDeny(string requestId) => DenyPrefix + requestId;

    public static string ForOther(string requestId) => OtherPrefix + requestId;

    public static bool TryParse(string? data, out ExtraTimeCallbackRequest request)
    {
        request = default;
        if (string.IsNullOrWhiteSpace(data))
        {
            return false;
        }

        if (data.StartsWith(ApprovePrefix, StringComparison.Ordinal))
        {
            var rest = data[ApprovePrefix.Length..];
            if (rest.Length == 0)
            {
                return false;
            }

            var separatorIndex = rest.IndexOf(':');
            if (separatorIndex < 0)
            {
                request = new ExtraTimeCallbackRequest(rest, ExtraTimeCallbackAction.Approve, null);
                return true;
            }

            var minutesText = rest[..separatorIndex];
            var requestId = rest[(separatorIndex + 1)..];
            if (requestId.Length == 0
                || !int.TryParse(
                    minutesText,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var minutes)
                || !ExtraTimeRequestRules.IsValidMinutes(minutes))
            {
                return false;
            }

            request = new ExtraTimeCallbackRequest(
                requestId,
                ExtraTimeCallbackAction.Approve,
                minutes);
            return true;
        }

        if (data.StartsWith(DenyPrefix, StringComparison.Ordinal))
        {
            var requestId = data[DenyPrefix.Length..];
            if (requestId.Length == 0)
            {
                return false;
            }

            request = new ExtraTimeCallbackRequest(requestId, ExtraTimeCallbackAction.Deny, null);
            return true;
        }

        if (data.StartsWith(OtherPrefix, StringComparison.Ordinal))
        {
            var requestId = data[OtherPrefix.Length..];
            if (requestId.Length == 0)
            {
                return false;
            }

            request = new ExtraTimeCallbackRequest(requestId, ExtraTimeCallbackAction.Other, null);
            return true;
        }

        return false;
    }
}
