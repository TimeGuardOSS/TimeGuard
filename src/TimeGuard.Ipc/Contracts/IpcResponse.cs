namespace TimeGuard.Ipc.Contracts;

/// <summary>Ответ службы на запрос по именованному каналу.</summary>
public sealed record IpcResponse
{
    public int ProtocolVersion { get; init; } = IpcProtocol.Version;

    public bool Success { get; init; }

    public string? ErrorCode { get; init; }

    public string? ErrorMessage { get; init; }

    public IpcStatusSnapshot? Status { get; init; }

    public IpcStatusSummarySnapshot? StatusSummary { get; init; }

    public IpcStatisticsSnapshot? Statistics { get; init; }

    public IpcApplicationsSnapshot? Applications { get; init; }

    public IpcTelegramSettingsSnapshot? TelegramSettings { get; init; }

    public IpcExtraTimeRequestSnapshot? ExtraTimeRequest { get; init; }

    public IpcUpdateStatusSnapshot? UpdateStatus { get; init; }

    public static IpcResponse Ok(IpcStatusSnapshot status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return new IpcResponse
        {
            Success = true,
            Status = status,
        };
    }

    public static IpcResponse OkSummary(IpcStatusSummarySnapshot summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return new IpcResponse
        {
            Success = true,
            StatusSummary = summary,
        };
    }

    /// <summary>Успешный ответ без снимка статуса (например, для телеметрии агента).</summary>
    public static IpcResponse Accepted() =>
        new()
        {
            Success = true,
        };

    public static IpcResponse OkStatistics(IpcStatisticsSnapshot statistics)
    {
        ArgumentNullException.ThrowIfNull(statistics);
        return new IpcResponse
        {
            Success = true,
            Statistics = statistics,
        };
    }

    public static IpcResponse OkApplications(IpcApplicationsSnapshot applications)
    {
        ArgumentNullException.ThrowIfNull(applications);
        return new IpcResponse
        {
            Success = true,
            Applications = applications,
        };
    }

    public static IpcResponse OkTelegramSettings(IpcTelegramSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new IpcResponse
        {
            Success = true,
            TelegramSettings = settings,
        };
    }

    public static IpcResponse OkExtraTimeRequest(IpcExtraTimeRequestSnapshot request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new IpcResponse
        {
            Success = true,
            ExtraTimeRequest = request,
        };
    }

    public static IpcResponse OkUpdateStatus(IpcUpdateStatusSnapshot updateStatus)
    {
        ArgumentNullException.ThrowIfNull(updateStatus);
        return new IpcResponse
        {
            Success = true,
            UpdateStatus = updateStatus,
        };
    }

    public static IpcResponse Error(string errorCode, string errorMessage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);
        return new IpcResponse
        {
            Success = false,
            ErrorCode = errorCode,
            ErrorMessage = errorMessage,
        };
    }
}
