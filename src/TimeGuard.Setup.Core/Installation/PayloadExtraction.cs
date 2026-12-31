namespace TimeGuard.Setup.Core.Installation;

/// <summary>Поток встроенного payload установщика.</summary>
public interface IPayloadSource
{
    Stream OpenPayload();
}

/// <summary>Результат распаковки и проверки payload.</summary>
public sealed record ExtractedPayload(string AppDirectory, PayloadManifest Manifest);

/// <summary>Прогресс распаковки payload.</summary>
public sealed record PayloadProgress(long ProcessedBytes, long TotalBytes, string CurrentFile)
{
    public double Fraction => TotalBytes <= 0 ? 0 : Math.Clamp((double)ProcessedBytes / TotalBytes, 0, 1);
}

/// <summary>Распаковка payload с проверкой манифеста и хешей файлов.</summary>
public interface IPayloadExtractor
{
    Task<ExtractedPayload> ExtractAsync(
        Stream payload,
        string workspaceDirectory,
        IProgress<PayloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
