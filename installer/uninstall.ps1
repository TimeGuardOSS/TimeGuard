#requires -Version 5.1
<#
.SYNOPSIS
Удаляет TimeGuard, установленный из архива.

.DESCRIPTION
Останавливает и удаляет службу TimeGuardSvc, завершает процессы агента из
установленного каталога, удаляет ярлыки и C:\Program Files\TimeGuard.
По умолчанию спрашивает, удалять ли данные в %ProgramData%\TimeGuard
(ответ по умолчанию — нет). Запускать от администратора.

.PARAMETER KeepData
Сохранить данные без вопроса.

.PARAMETER RemoveData
Удалить данные без вопроса.
#>
[CmdletBinding()]
param(
    [switch]$KeepData,
    [switch]$RemoveData
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'InstallerCommon.ps1')

Assert-Administrator

if ($KeepData -and $RemoveData) {
    throw 'Нельзя одновременно указывать -KeepData и -RemoveData.'
}

$shouldRemoveData = $false
if ($KeepData) {
    $shouldRemoveData = $false
}
elseif ($RemoveData) {
    $shouldRemoveData = $true
}
else {
    $inputRedirected = $true
    try {
        $inputRedirected = [Console]::IsInputRedirected
    }
    catch {
        $inputRedirected = $true
    }

    if (-not [Environment]::UserInteractive -or $inputRedirected) {
        throw 'Неинтерактивный запуск: укажите -KeepData (сохранить данные) или -RemoveData (удалить данные).'
    }

    $dataDir = Get-TimeGuardDataDirectory
    $answer = Read-Host "Удалить также данные TimeGuard в '$dataDir'? (y/N)"
    if ($null -ne $answer -and $answer.Trim() -match '^(y|yes|д|да)$') {
        $shouldRemoveData = $true
    }
}

$serviceName = Get-TimeGuardServiceName
$installDir = Get-TimeGuardInstallDirectory

if (Test-TimeGuardServiceExists -ServiceName $serviceName) {
    Stop-TimeGuardService -ServiceName $serviceName
    Remove-TimeGuardService -ServiceName $serviceName
}

Stop-TimeGuardAgentProcesses -InstallDirectory $installDir
Remove-TimeGuardShortcut -ShortcutPath (Get-TimeGuardStartMenuShortcutPath)
Remove-TimeGuardShortcut -ShortcutPath (Get-TimeGuardDesktopShortcutPath)

if (Test-Path -LiteralPath $installDir -PathType Container) {
    Remove-Item -LiteralPath $installDir -Recurse -Force
}

if ($shouldRemoveData) {
    Remove-TimeGuardDataDirectory
    Write-Host "TimeGuard удалён вместе с данными в '$(Get-TimeGuardDataDirectory)'."
}
else {
    Write-Host "TimeGuard удалён. Данные в '$(Get-TimeGuardDataDirectory)' сохранены."
}
