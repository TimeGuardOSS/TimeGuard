#requires -Version 5.1
<#
.SYNOPSIS
Устанавливает TimeGuard из распакованного архива в Program Files.

.DESCRIPTION
Копирует приложение, службу и CLI в C:\Program Files\TimeGuard, регистрирует
службу TimeGuardSvc от LocalSystem с автоперезапуском, ограничивает DACL службы
и создаёт ярлык настроек в общем меню «Пуск». Запускать от администратора.

.PARAMETER DesktopShortcut
Дополнительно создать ярлык «Настройки TimeGuard» на общем рабочем столе.
#>
[CmdletBinding()]
param(
    [switch]$DesktopShortcut
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'InstallerCommon.ps1')

Assert-Administrator

$serviceName = Get-TimeGuardServiceName
if (Test-TimeGuardServiceExists -ServiceName $serviceName) {
    throw "Служба '$serviceName' уже установлена. Сначала удалите предыдущую версию с помощью uninstall.ps1."
}

$sourceDir = Join-Path $PSScriptRoot 'app'
$requiredFiles = @('TimeGuardSvc.exe', 'TimeGuard.App.exe', 'TimeGuardCli.exe')
$missingFiles = @()
foreach ($fileName in $requiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $sourceDir $fileName) -PathType Leaf)) {
        $missingFiles += $fileName
    }
}

if ($missingFiles.Count -gt 0) {
    throw "В каталоге '$sourceDir' отсутствуют файлы: $($missingFiles -join ', ')."
}

$installDir = Get-TimeGuardInstallDirectory
if (Test-Path -LiteralPath $installDir) {
    Remove-Item -LiteralPath $installDir -Recurse -Force
}

New-Item -ItemType Directory -Path $installDir -Force | Out-Null
Copy-Item -Path (Join-Path $sourceDir '*') -Destination $installDir -Recurse -Force

foreach ($fileName in $requiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $installDir $fileName) -PathType Leaf)) {
        throw "Не удалось скопировать '$fileName' в '$installDir'."
    }
}

Set-TimeGuardInstallAcl -Path $installDir

$serviceExe = Join-Path $installDir 'TimeGuardSvc.exe'
Register-TimeGuardService -BinaryPath $serviceExe -ServiceName $serviceName
Start-TimeGuardService -ServiceName $serviceName

$appExe = Join-Path $installDir 'TimeGuard.App.exe'
New-TimeGuardShortcut `
    -ShortcutPath (Get-TimeGuardStartMenuShortcutPath) `
    -TargetPath $appExe `
    -Arguments '--settings' `
    -WorkingDirectory $installDir `
    -Description 'Настройки TimeGuard'

if ($DesktopShortcut) {
    New-TimeGuardShortcut `
        -ShortcutPath (Get-TimeGuardDesktopShortcutPath) `
        -TargetPath $appExe `
        -Arguments '--settings' `
        -WorkingDirectory $installDir `
        -Description 'Настройки TimeGuard'
}

Write-Host "TimeGuard установлен в '$installDir'. Служба '$serviceName' запущена от LocalSystem."
Write-Host 'Ярлык «Настройки TimeGuard» создан в общем меню «Пуск».'
if ($DesktopShortcut) {
    Write-Host 'Ярлык «Настройки TimeGuard» создан на общем рабочем столе.'
}
