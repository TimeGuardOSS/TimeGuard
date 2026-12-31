namespace TimeGuard.Service.Updates;

/// <summary>
/// Parameters of the update module: HTTP request timeout, delay between attempts after a
/// failed check and the maximum accepted response size. Defaults are used in production;
/// tests may reduce the values.
/// </summary>
public sealed class UpdateOptions
{
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromHours(1);
    public const int DefaultMaxResponseBytes = 4 * 1024 * 1024;

    public TimeSpan RequestTimeout { get; init; } = DefaultRequestTimeout;

    public TimeSpan RetryDelay { get; init; } = DefaultRetryDelay;

    public int MaxResponseBytes { get; init; } = DefaultMaxResponseBytes;

    public void Validate()
    {
        if (RequestTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(RequestTimeout),
                RequestTimeout,
                "The update request timeout must be positive.");
        }

        if (RetryDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(RetryDelay),
                RetryDelay,
                "The update retry delay must be positive.");
        }

        if (MaxResponseBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxResponseBytes),
                MaxResponseBytes,
                "The maximum update response size must be positive.");
        }
    }
}
