using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>
/// Состояние одного запуска установки, разделяемое шагами конвейера.
/// Шаги записывают сюда созданные изменения, чтобы откат знал, что отменять.
/// </summary>
internal sealed class InstallationRun
{
    public InstallationRun(
        SetupPaths paths,
        InstallRequest request,
        ISetupLog log,
        string workspaceDirectory)
    {
        Paths = paths ?? throw new ArgumentNullException(nameof(paths));
        Request = request ?? throw new ArgumentNullException(nameof(request));
        Log = log ?? throw new ArgumentNullException(nameof(log));
        WorkspaceDirectory = workspaceDirectory ?? throw new ArgumentNullException(nameof(workspaceDirectory));
    }

    public SetupPaths Paths { get; }

    public InstallRequest Request { get; }

    public ISetupLog Log { get; }

    public string WorkspaceDirectory { get; }

    public bool PinRequested => !string.IsNullOrEmpty(Request.Pin);

    public ExistingInstallation? ExistingInstallation { get; set; }

    public string? ExtractedAppDirectory { get; set; }

    public PayloadManifest? Manifest { get; set; }

    public bool InstallDirectoryTouched { get; set; }

    public List<string> CreatedShortcuts { get; } = [];

    public bool ServiceRegistered { get; set; }

    public bool ServiceStarted { get; set; }

    public bool UninstallRegistered { get; set; }

    public bool PinSet { get; set; }

    public string? PinMessage { get; set; }
}
