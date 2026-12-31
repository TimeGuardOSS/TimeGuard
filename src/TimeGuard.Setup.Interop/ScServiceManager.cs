using System.Text.RegularExpressions;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Interop;

/// <summary>
/// Управление службой TimeGuardSvc через sc.exe: регистрация от LocalSystem с автозапуском,
/// восстановлением после сбоя, ограниченным DACL; ожидание состояний Running/Stopped и удаление.
/// Команды и SDDL повторяют installer/InstallerCommon.ps1. Требует проверки на Windows VM.
/// </summary>
public sealed partial class ScServiceManager : IServiceManager
{
    private const string ServiceName = SetupConstants.ServiceName;
    private const string ScTimeout = "30";

    /// <summary>
    /// Действия восстановления SCM: перезапуск через 5, 10, 30, 60, 120 и 300 с.
    /// Если сбоев больше, чем действий в списке, SCM повторяет последнее действие
    /// бессрочно (SERVICE_FAILURE_ACTIONS), поэтому восстановление не исчерпывается.
    /// Точная копия Set-TimeGuardServiceRecovery из installer/InstallerCommon.ps1.
    /// </summary>
    public const string ServiceRecoveryActions =
        "restart/5000/restart/10000/restart/30000/restart/60000/restart/120000/restart/300000";

    /// <summary>Точная копия Get-TimeGuardServiceSddl из installer/InstallerCommon.ps1.</summary>
    public const string ServiceSddl =
        "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)" +
        "(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)" +
        "(A;;CCLCSWLOCRRC;;;BU)" +
        "(A;;CCLCSWLOCRRC;;;IU)" +
        "(A;;CCLCSWLOCRRC;;;SU)";

    private readonly IProcessRunner _runner;
    private readonly string _scPath;
    private readonly TimeSpan _pollInterval;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly ISetupLog? _log;

    public ScServiceManager(
        IProcessRunner runner,
        string? scPath = null,
        TimeSpan? pollInterval = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        ISetupLog? log = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _scPath = scPath ?? WindowsToolPaths.ScExePath;
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(500);
        if (_pollInterval <= TimeSpan.Zero)
        {
            _pollInterval = TimeSpan.FromMilliseconds(500);
        }

        _delay = delay ?? Task.Delay;
        _log = log;
    }

    public bool Exists()
    {
        var result = _runner.Run(_scPath, ["query", ServiceName], TimeSpan.FromSeconds(int.Parse(ScTimeout)));
        _log?.Info($"sc.exe query {ServiceName} -> код {result.ExitCode}.");
        return InterpretExists(result);
    }

    public async Task RegisterAsync(
        ServiceRegistration registration,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);

        cancellationToken.ThrowIfCancellationRequested();
        if (await ExistsAsync(cancellationToken).ConfigureAwait(false))
        {
            // При обновлении поверх установленной версии служба уже существует:
            // sc create вернул бы 1073, поэтому обновляем её параметры на месте.
            log.Info($"sc.exe: обновление параметров существующей службы {ServiceName}.");
            await RunCheckedAsync(
                    [
                        "config", ServiceName,
                        "binPath=", registration.BinaryPath,
                        "DisplayName=", registration.DisplayName,
                        "start=", "auto",
                        "obj=", "LocalSystem",
                    ],
                    "sc config",
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            log.Info($"sc.exe: создание службы {ServiceName} от LocalSystem с автозапуском.");
            await RunCheckedAsync(
                    [
                        "create", ServiceName,
                        "binPath=", registration.BinaryPath,
                        "DisplayName=", registration.DisplayName,
                        "start=", "auto",
                        "obj=", "LocalSystem",
                    ],
                    "sc create",
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await RunCheckedAsync(
                ["description", ServiceName, registration.Description],
                "sc description",
                cancellationToken)
            .ConfigureAwait(false);

        await RunCheckedAsync(
                ["failure", ServiceName, "reset=", "86400", "actions=", ServiceRecoveryActions],
                "sc failure",
                cancellationToken)
            .ConfigureAwait(false);

        await RunCheckedAsync(
                ["failureflag", ServiceName, "1"],
                "sc failureflag",
                cancellationToken)
            .ConfigureAwait(false);

        await RunCheckedAsync(
                ["sdset", ServiceName, ServiceSddl],
                "sc sdset",
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task StartAsync(
        TimeSpan timeout,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        log.Info($"sc.exe: запуск службы {ServiceName}, ожидание до {timeout.TotalSeconds:0} с.");
        var start = await _runner
            .RunAsync(_scPath, ["start", ServiceName], TimeSpan.FromSeconds(int.Parse(ScTimeout)), cancellationToken)
            .ConfigureAwait(false);

        // 1056 — служба уже запущена; это не ошибка для установщика.
        if (start.ExitCode != 0 && start.ExitCode != 1056)
        {
            throw Failure("sc start", start);
        }

        var deadline = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = await QueryStateAsync(cancellationToken).ConfigureAwait(false);
            if (state == 4)
            {
                return;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new SetupOperationException(
                    $"Служба '{ServiceName}' не перешла в состояние Running за {timeout.TotalSeconds:0} с" +
                    (state is null ? " (служба не найдена)." : $" (состояние {state})."));
            }

            await _delay(_pollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task StopAsync(
        TimeSpan timeout,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        log.Info($"sc.exe: остановка службы {ServiceName}, ожидание до {timeout.TotalSeconds:0} с.");
        var stateBefore = await QueryStateAsync(cancellationToken).ConfigureAwait(false);
        if (stateBefore is null || stateBefore == 1)
        {
            return;
        }

        var stop = await _runner
            .RunAsync(_scPath, ["stop", ServiceName], TimeSpan.FromSeconds(int.Parse(ScTimeout)), cancellationToken)
            .ConfigureAwait(false);
        // 1062 — служба не запущена; 1061 — команда недоступна в текущем состоянии;
        // 1060 — служба уже удалена. Фактическое состояние всё равно проверяем опросом.
        if (stop.ExitCode != 0 && stop.ExitCode is not (1062 or 1061 or 1060))
        {
            throw Failure("sc stop", stop);
        }

        var deadline = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = await QueryStateAsync(cancellationToken).ConfigureAwait(false);
            if (state is null or 1)
            {
                return;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new SetupOperationException(
                    $"Служба '{ServiceName}' не остановилась за {timeout.TotalSeconds:0} с (состояние {state}).");
            }

            await _delay(_pollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task DeleteAsync(
        TimeSpan timeout,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        log.Info($"sc.exe: удаление службы {ServiceName}.");
        var delete = await _runner
            .RunAsync(_scPath, ["delete", ServiceName], TimeSpan.FromSeconds(int.Parse(ScTimeout)), cancellationToken)
            .ConfigureAwait(false);
        if (delete.ExitCode != 0 && !IsMissingService(delete))
        {
            throw Failure("sc delete", delete);
        }

        var deadline = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var query = await RunSc(["query", ServiceName], cancellationToken).ConfigureAwait(false);
            if (query.ExitCode == 0 && !IsMarkedForDeletion(query))
            {
                if (DateTimeOffset.UtcNow >= deadline)
                {
                    throw new SetupOperationException(
                        $"Служба '{ServiceName}' не удалена из SCM за {timeout.TotalSeconds:0} с.");
                }

                await _delay(_pollInterval, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (query.ExitCode == 0 && IsMarkedForDeletion(query))
            {
                if (DateTimeOffset.UtcNow >= deadline)
                {
                    throw new SetupOperationException(
                        $"Служба '{ServiceName}' помечена к удалению, но не удалена за {timeout.TotalSeconds:0} с.");
                }

                await _delay(_pollInterval, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!IsMissingService(query))
            {
                throw Failure("sc query", query);
            }

            return;
        }
    }

    private async Task<bool> ExistsAsync(CancellationToken cancellationToken)
    {
        var result = await RunSc(["query", ServiceName], cancellationToken).ConfigureAwait(false);
        return InterpretExists(result);
    }

    private static bool InterpretExists(ProcessResult result)
    {
        if (result.ExitCode == 0)
        {
            return true;
        }

        if (IsMissingService(result))
        {
            return false;
        }

        throw Failure("sc query", result);
    }

    private async Task<int?> QueryStateAsync(CancellationToken cancellationToken)
    {
        var query = await RunSc(["query", ServiceName], cancellationToken).ConfigureAwait(false);
        if (query.ExitCode == 0)
        {
            return ParseState(query.StandardOutput, query.StandardError);
        }

        if (IsMissingService(query))
        {
            return null;
        }

        throw Failure("sc query", query);
    }

    /// <summary>Извлекает числовой код состояния из вывода sc query (не зависит от языка).</summary>
    public static int? ParseState(string standardOutput, string standardError = "")
    {
        var text = $"{standardOutput}\n{standardError}";
        var match = StateRegex().Match(text);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var state))
        {
            return state;
        }

        return null;
    }

    private async Task<ProcessResult> RunSc(IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        var result = await _runner
            .RunAsync(_scPath, arguments, TimeSpan.FromSeconds(int.Parse(ScTimeout)), cancellationToken)
            .ConfigureAwait(false);
        _log?.Info($"sc.exe {string.Join(' ', arguments)} -> код {result.ExitCode}.");
        return result;
    }

    private async Task RunCheckedAsync(IReadOnlyList<string> arguments, string operation, CancellationToken cancellationToken)
    {
        var result = await RunSc(arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw Failure(operation, result);
        }
    }

    private static bool IsMissingService(ProcessResult result) =>
        result.ExitCode == 1060
        || result.StandardOutput.Contains("1060", StringComparison.Ordinal)
        || result.StandardError.Contains("1060", StringComparison.Ordinal)
        || result.StandardOutput.Contains("does not exist", StringComparison.OrdinalIgnoreCase);

    private static bool IsMarkedForDeletion(ProcessResult result) =>
        result.ExitCode == 1072
        || result.StandardOutput.Contains("marked for deletion", StringComparison.OrdinalIgnoreCase)
        || result.StandardError.Contains("marked for deletion", StringComparison.OrdinalIgnoreCase);

    private static SetupOperationException Failure(string operation, ProcessResult result)
    {
        var details = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
        details = details.Trim();
        var suffix = string.IsNullOrEmpty(details) ? string.Empty : $": {details}";
        return new SetupOperationException($"{operation} завершился с кодом {result.ExitCode}{suffix}");
    }

    [GeneratedRegex(@":\s*([1-7])\s+[A-Za-zА-Яа-я]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StateRegex();
}

/// <summary>Пути стандартных утилит Windows.</summary>
public static class WindowsToolPaths
{
    public static string System32Directory
    {
        get
        {
            var systemRoot = Environment.GetEnvironmentVariable("SystemRoot");
            if (!string.IsNullOrWhiteSpace(systemRoot))
            {
                return Path.Combine(systemRoot, "System32");
            }

            return Environment.GetFolderPath(Environment.SpecialFolder.System);
        }
    }

    public static string ScExePath => Path.Combine(System32Directory, "sc.exe");

    public static string IcaclsExePath => Path.Combine(System32Directory, "icacls.exe");

    public static string PowerShellExePath
    {
        get
        {
            var systemRoot = Environment.GetEnvironmentVariable("SystemRoot");
            if (!string.IsNullOrWhiteSpace(systemRoot))
            {
                return Path.Combine(
                    systemRoot,
                    "System32",
                    "WindowsPowerShell",
                    "v1.0",
                    "powershell.exe");
            }

            return "powershell.exe";
        }
    }
}
