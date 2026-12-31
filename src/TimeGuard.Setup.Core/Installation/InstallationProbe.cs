using TimeGuard.Setup.Core.Security;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Определяет наличие существующей установки по SCM, каталогу и реестру.</summary>
public sealed class InstallationProbe : IInstallationProbe
{
    private readonly IServiceManager _serviceManager;
    private readonly IFileInstaller _fileInstaller;
    private readonly ISystemIntegration _systemIntegration;

    public InstallationProbe(
        IServiceManager serviceManager,
        IFileInstaller fileInstaller,
        ISystemIntegration systemIntegration)
    {
        _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
        _fileInstaller = fileInstaller ?? throw new ArgumentNullException(nameof(fileInstaller));
        _systemIntegration = systemIntegration ?? throw new ArgumentNullException(nameof(systemIntegration));
    }

    public ExistingInstallation Detect(SetupPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return new ExistingInstallation(
            _serviceManager.Exists(),
            _fileInstaller.DirectoryExists(paths.InstallDirectory),
            _systemIntegration.GetRegisteredVersion(),
            PinFileInspector.IsPinSet(paths.PinFilePath));
    }
}

/// <summary>Считывает встроенный payload из ресурса сборки установщика.</summary>
public sealed class EmbeddedPayloadSource : IPayloadSource
{
    public const string DefaultResourceName = "TimeGuard.Setup.payload.zip";

    private readonly System.Reflection.Assembly _assembly;
    private readonly string _resourceName;

    public EmbeddedPayloadSource(
        System.Reflection.Assembly? assembly = null,
        string resourceName = DefaultResourceName)
    {
        _assembly = assembly ?? typeof(EmbeddedPayloadSource).Assembly;
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        _resourceName = resourceName;
    }

    public Stream OpenPayload()
    {
        var stream = _assembly.GetManifestResourceStream(_resourceName);
        if (stream is null)
        {
            throw new InvalidOperationException(
                $"В установщике отсутствует встроенный payload «{_resourceName}». Соберите установщик скриптом build.sh или build.ps1.");
        }

        return stream;
    }

    public bool Exists => _assembly.GetManifestResourceInfo(_resourceName) is not null;
}
