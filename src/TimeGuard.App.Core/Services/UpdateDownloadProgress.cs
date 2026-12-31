namespace TimeGuard.App.Core.Services;

/// <summary>Progress reported while downloading an update installer.</summary>
public sealed record UpdateDownloadProgress(long BytesReceived, long? TotalBytes)
{
    public double? Fraction => TotalBytes is > 0
        ? Math.Clamp((double)BytesReceived / TotalBytes.Value, 0d, 1d)
        : null;
}
