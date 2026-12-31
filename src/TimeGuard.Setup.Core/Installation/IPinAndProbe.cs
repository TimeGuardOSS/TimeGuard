using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Результат попытки установить PIN через службу.</summary>
public sealed record PinSetupResult(bool Succeeded, bool Retryable, string? Message)
{
    public static PinSetupResult Success() => new(true, false, null);

    public static PinSetupResult Failed(string message, bool retryable = false) =>
        new(false, retryable, message);
}

/// <summary>Установка первоначального PIN по IPC после запуска службы.</summary>
public interface IPinSetter
{
    Task<PinSetupResult> SetInitialPinAsync(
        string pin,
        ISetupLog log,
        CancellationToken cancellationToken = default);
}

/// <summary>Обнаружение установленного TimeGuard и признака заданного PIN.</summary>
public interface IInstallationProbe
{
    ExistingInstallation Detect(SetupPaths paths);
}

/// <summary>Состояние существующей установки TimeGuard на момент запуска установщика.</summary>
public sealed record ExistingInstallation(
    bool ServiceExists,
    bool InstallDirectoryExists,
    string? RegisteredVersion,
    bool PinSet)
{
    public bool IsInstalled =>
        ServiceExists || InstallDirectoryExists || !string.IsNullOrWhiteSpace(RegisteredVersion);
}

/// <summary>Запуск файлов и приложений из UI установщика/деинсталлятора.</summary>
public interface IShellLauncher
{
    void OpenFile(string filePath);

    void StartApplication(string executablePath, string arguments);
}
