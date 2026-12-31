namespace TimeGuard.Setup.Core.Installation;

/// <summary>
/// Текст PowerShell-скрипта, который после выхода деинсталлятора удаляет каталог
/// установки (файлы запущенного процесса заняты до его завершения) и дописывает итог в журнал.
/// </summary>
public static class CleanupScriptBuilder
{
    public const string ScriptFileNamePrefix = "cleanup-";

    public static string Build()
    {
        return string.Join(
            '\n',
            "param(",
            "    [Parameter(Mandatory = $true)][int]$ProcessId,",
            "    [Parameter(Mandatory = $true)][string]$Directory,",
            "    [Parameter(Mandatory = $true)][string]$LogPath",
            ")",
            string.Empty,
            "$ErrorActionPreference = 'SilentlyContinue'",
            "while (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) {",
            "    Start-Sleep -Milliseconds 250",
            "}",
            string.Empty,
            "for ($attempt = 0; $attempt -lt 120; $attempt++) {",
            "    if (-not (Test-Path -LiteralPath $Directory)) { break }",
            "    Remove-Item -LiteralPath $Directory -Recurse -Force -ErrorAction SilentlyContinue",
            "    if (-not (Test-Path -LiteralPath $Directory)) { break }",
            "    Start-Sleep -Milliseconds 500",
            "}",
            string.Empty,
            "$stamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'",
            "if (-not [string]::IsNullOrWhiteSpace($LogPath)) {",
            "    try {",
            "        if (Test-Path -LiteralPath $Directory) {",
            "            $line = \"[$stamp] [ERROR] Не удалось удалить каталог установки: $Directory\"",
            "        } else {",
            "            $line = \"[$stamp] [INFO] Каталог установки удалён: $Directory\"",
            "        }",
            "        $logDirectory = Split-Path -Parent $LogPath",
            "        if (-not [string]::IsNullOrWhiteSpace($logDirectory) -and -not (Test-Path -LiteralPath $logDirectory)) {",
            "            New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null",
            "        }",
            "        [System.IO.File]::AppendAllText($LogPath, $line + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false)))",
            "    } catch {}",
            "}",
            "Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue",
            string.Empty);
    }
}
