using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Замена файлов в каталоге установки и проверка обязательных файлов.</summary>
internal sealed class CopyFilesStep : IInstallationStep
{
    private readonly IFileInstaller _files;

    public CopyFilesStep(IFileInstaller files)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    public async Task ExecuteAsync(
        InstallationRun run,
        InstallationProgressReporter reporter,
        CancellationToken cancellationToken)
    {
        var log = run.Log;
        if (string.IsNullOrWhiteSpace(run.ExtractedAppDirectory))
        {
            throw new InvalidOperationException("Не распакован payload для копирования файлов.");
        }

        reporter.Begin(SetupStepKind.CopyFiles);
        run.InstallDirectoryTouched = true;
        _files.PrepareInstallDirectory(run.Paths.InstallDirectory);
        var copyProgress = new InlineProgress<CopyProgress>(p =>
            reporter.ReportFraction(SetupStepKind.CopyFiles, p.Fraction, p.CurrentFile));
        await _files
            .CopyDirectoryAsync(
                run.ExtractedAppDirectory,
                run.Paths.InstallDirectory,
                copyProgress,
                cancellationToken)
            .ConfigureAwait(false);
        _files.VerifyRequiredFiles(run.Paths.InstallDirectory, SetupConstants.RequiredInstallFiles);
        reporter.Complete(SetupStepKind.CopyFiles, run.Paths.InstallDirectory);
        log.Info($"Файлы скопированы в «{run.Paths.InstallDirectory}».");
    }
}
