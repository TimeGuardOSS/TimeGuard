using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Распаковка встроенного payload во временный каталог и проверка манифеста.</summary>
internal sealed class ExtractPayloadStep : IInstallationStep
{
    private readonly IPayloadSource _payloadSource;
    private readonly IPayloadExtractor _extractor;
    private readonly IFileInstaller _files;

    public ExtractPayloadStep(
        IPayloadSource payloadSource,
        IPayloadExtractor extractor,
        IFileInstaller files)
    {
        _payloadSource = payloadSource ?? throw new ArgumentNullException(nameof(payloadSource));
        _extractor = extractor ?? throw new ArgumentNullException(nameof(extractor));
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    public async Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        var log = run.Log;
        reporter.Begin(SetupStepKind.ExtractPayload);
        _files.EnsureDirectory(run.WorkspaceDirectory);
        string extractedAppDirectory;
        PayloadManifest manifest;
        await using (var payloadStream = _payloadSource.OpenPayload())
        {
            var extractProgress = new InlineProgress<PayloadProgress>(p =>
                reporter.ReportFraction(SetupStepKind.ExtractPayload, p.Fraction, p.CurrentFile));
            var extracted = await _extractor
                .ExtractAsync(payloadStream, run.WorkspaceDirectory, extractProgress, cancellationToken)
                .ConfigureAwait(false);
            extractedAppDirectory = extracted.AppDirectory;
            manifest = extracted.Manifest;
        }

        if (!string.Equals(manifest.Version, run.Request.Version, StringComparison.OrdinalIgnoreCase))
        {
            log.Warn(
                $"Версия payload в манифесте ({manifest.Version}) отличается от версии установщика ({run.Request.Version}).");
        }

        _files.VerifyRequiredFiles(extractedAppDirectory, SetupConstants.RequiredInstallFiles);
        reporter.Complete(
            SetupStepKind.ExtractPayload,
            $"Файлов: {manifest.Files.Count}, размер: {FormatBytes(manifest.TotalBytes)}");
        log.Info($"Payload проверен: файлов {manifest.Files.Count}, {manifest.TotalBytes} байт.");

        run.ExtractedAppDirectory = extractedAppDirectory;
        run.Manifest = manifest;
    }

    internal static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} Б";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:0.0} КБ";
        }

        return $"{bytes / (1024.0 * 1024.0):0.0} МБ";
    }
}
