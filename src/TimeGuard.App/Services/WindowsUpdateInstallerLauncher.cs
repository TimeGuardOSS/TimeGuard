using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Services;

/// <summary>
/// Starts the verified installer with the Windows UAC prompt (runas) and no extra
/// arguments so the normal update wizard handles service stop, replacement and restart.
/// User cancellation of UAC is reported as a cancelled operation.
/// </summary>
public sealed class WindowsUpdateInstallerLauncher : IUpdateInstallerLauncher
{
    private const int ErrorCancelled = 1223;

    public Task<OperationResult> LaunchAsync(
        string installerPath,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult.Cancel());
        }

        if (string.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
        {
            return Task.FromResult(OperationResult.Fail("The update installer file was not found."));
        }

        var fullPath = Path.GetFullPath(installerPath);
        if (!string.Equals(Path.GetExtension(fullPath), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(OperationResult.Fail("The update installer path is invalid."));
        }

        try
        {
            var startInfo = new ProcessStartInfo(fullPath)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(fullPath) ?? string.Empty,
            };
            var process = Process.Start(startInfo);
            return Task.FromResult(
                process is null
                    ? OperationResult.Fail("The update installer could not be started.")
                    : OperationResult.Ok());
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return Task.FromResult(OperationResult.Cancel());
        }
        catch (Win32Exception ex)
        {
            return Task.FromResult(OperationResult.Fail(ex.Message));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(OperationResult.Fail(ex.Message));
        }
    }
}
