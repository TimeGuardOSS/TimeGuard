#requires -Version 5.1
<#
.SYNOPSIS
Собирает установщик TimeGuard-Setup-<версия>-win-x64.exe и архив TimeGuard-<версия>-win-x64.zip.

.DESCRIPTION
Публикует службу, WPF-приложение, CLI и деинсталлятор под win-x64 с --self-contained true
в конфигурации Release. Служба, приложение, CLI и деинсталлятор попадают в общий каталог app/.
Затем собирается встроенный payload (manifest.json + app/) и самодостаточный установщик
TimeGuardSetup.exe с UAC-манифестом; он копируется в artifacts как основной артефакт.
Прежний архив со скриптами установки и README.md остаётся как дополнительный способ установки.

.PARAMETER Version
Версия в именах артефактов и в сборках. По умолчанию 1.0.0.
#>
[CmdletBinding()]
param(
    [string]$Version = '1.0.0'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# В неинтерактивных сессиях (например, по SSH) Write-Progress может падать
# с ошибкой доступа к буферу консоли.
$ProgressPreference = 'SilentlyContinue'

if ([string]::IsNullOrWhiteSpace($Version) -or $Version -eq '.' -or $Version -eq '..' -or $Version.StartsWith('-')) {
    throw "Недопустимая версия '$Version'."
}
if ($Version -notmatch '^[A-Za-z0-9._-]+$') {
    throw "Версия '$Version' содержит недопустимые символы. Разрешены латинские буквы, цифры, точка, дефис и подчёркивание."
}

$root = $PSScriptRoot
$artifactsDir = Join-Path $root 'artifacts'
$stageDir = Join-Path $artifactsDir 'stage'
$toolsStageDir = Join-Path $artifactsDir 'stage-tools'
$appDir = Join-Path $stageDir 'app'
$cliPublishDir = Join-Path $toolsStageDir 'cli'
$uninstallerPublishDir = Join-Path $toolsStageDir 'uninstaller'
$setupPublishDir = Join-Path $toolsStageDir 'setup'
$packagingPublishDir = Join-Path $toolsStageDir 'packaging'
$payloadZip = Join-Path $toolsStageDir 'payload.zip'
$setupExe = Join-Path $artifactsDir "TimeGuard-Setup-$Version-win-x64.exe"
$zipPath = Join-Path $artifactsDir "TimeGuard-$Version-win-x64.zip"
$checksumPath = Join-Path $artifactsDir 'SHA256SUMS'

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($null -eq $dotnet) {
    throw 'dotnet не найден в PATH. Установите .NET SDK для сборки.'
}

$readmePath = Join-Path $root 'README.md'
$readmeRuPath = Join-Path $root 'README.ru.md'
$licensePath = Join-Path $root 'LICENSE'
$releaseDocuments = @($readmePath, $readmeRuPath, $licensePath)
foreach ($documentPath in $releaseDocuments) {
    if (-not (Test-Path -LiteralPath $documentPath -PathType Leaf)) {
        throw "Required release document not found: $documentPath"
    }
}

$installerFiles = @('install.ps1', 'uninstall.ps1', 'InstallerCommon.ps1')
foreach ($fileName in $installerFiles) {
    $installerPath = Join-Path (Join-Path $root 'installer') $fileName
    if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
        throw "Не найден файл установщика: $installerPath"
    }
}

if (Test-Path -LiteralPath $stageDir) {
    Remove-Item -LiteralPath $stageDir -Recurse -Force
}
if (Test-Path -LiteralPath $toolsStageDir) {
    Remove-Item -LiteralPath $toolsStageDir -Recurse -Force
}
if (Test-Path -LiteralPath $checksumPath) {
    Remove-Item -LiteralPath $checksumPath -Force
}

New-Item -ItemType Directory -Path $appDir -Force | Out-Null
New-Item -ItemType Directory -Path $cliPublishDir -Force | Out-Null
New-Item -ItemType Directory -Path $uninstallerPublishDir -Force | Out-Null
New-Item -ItemType Directory -Path $setupPublishDir -Force | Out-Null
New-Item -ItemType Directory -Path $packagingPublishDir -Force | Out-Null

function Invoke-Dotnet {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments[0]) завершился с кодом $LASTEXITCODE."
    }
}

$serviceProject = Join-Path $root 'src\TimeGuard.Service\TimeGuard.Service.csproj'
$appProject = Join-Path $root 'src\TimeGuard.App\TimeGuard.App.csproj'
$cliProject = Join-Path $root 'src\TimeGuard.Cli\TimeGuard.Cli.csproj'
$uninstallerProject = Join-Path $root 'src\TimeGuard.Uninstaller\TimeGuard.Uninstaller.csproj'
$setupProject = Join-Path $root 'src\TimeGuard.Setup\TimeGuard.Setup.csproj'
$packagingProject = Join-Path $root 'tools\TimeGuard.Packaging\TimeGuard.Packaging.csproj'

Invoke-Dotnet @(
    'publish', $serviceProject,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', 'true',
    "-p:Version=$Version",
    '-o', $appDir,
    '--nologo', '-v', 'minimal'
)

Invoke-Dotnet @(
    'publish', $appProject,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', 'true',
    "-p:Version=$Version",
    '-o', $appDir,
    '--nologo', '-v', 'minimal'
)

Invoke-Dotnet @(
    'publish', $cliProject,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    "-p:Version=$Version",
    '-o', $cliPublishDir,
    '--nologo', '-v', 'minimal'
)

$cliExe = Join-Path $cliPublishDir 'TimeGuardCli.exe'
if (-not (Test-Path -LiteralPath $cliExe -PathType Leaf)) {
    throw "Не найден опубликованный CLI: $cliExe"
}
Copy-Item -LiteralPath $cliExe -Destination (Join-Path $appDir 'TimeGuardCli.exe') -Force

Invoke-Dotnet @(
    'publish', $uninstallerProject,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', 'true',
    "-p:Version=$Version",
    '-o', $uninstallerPublishDir,
    '--nologo', '-v', 'minimal'
)

$uninstallerExe = Join-Path $uninstallerPublishDir 'TimeGuardUninstall.exe'
if (-not (Test-Path -LiteralPath $uninstallerExe -PathType Leaf)) {
    throw "Не найден опубликованный деинсталлятор: $uninstallerExe"
}
Copy-Item -LiteralPath $uninstallerExe -Destination (Join-Path $appDir 'TimeGuardUninstall.exe') -Force

$requiredAppFiles = @(
    'TimeGuardSvc.exe',
    'TimeGuard.App.exe',
    'TimeGuardCli.exe',
    'TimeGuardUninstall.exe',
    'coreclr.dll',
    'hostfxr.dll'
)
foreach ($fileName in $requiredAppFiles) {
    $filePath = Join-Path $appDir $fileName
    if (-not (Test-Path -LiteralPath $filePath -PathType Leaf)) {
        throw "В каталоге публикации отсутствует обязательный файл: $filePath"
    }
}

foreach ($documentPath in $releaseDocuments) {
    Copy-Item -LiteralPath $documentPath -Destination (Join-Path $appDir (Split-Path -Leaf $documentPath)) -Force
}

Invoke-Dotnet @(
    'build', $packagingProject,
    '-c', 'Release',
    '-o', $packagingPublishDir,
    '--nologo', '-v', 'minimal'
)
$packager = Join-Path $packagingPublishDir 'TimeGuard.Packaging.dll'
Invoke-Dotnet @($packager, 'payload', '--app', $appDir, '--version', $Version, '--output', $payloadZip)
if (-not (Test-Path -LiteralPath $payloadZip -PathType Leaf)) {
    throw "Payload не создан: $payloadZip"
}

foreach ($fileName in $installerFiles) {
    Copy-Item -LiteralPath (Join-Path (Join-Path $root 'installer') $fileName) -Destination $stageDir -Force
}
foreach ($documentPath in $releaseDocuments) {
    Copy-Item -LiteralPath $documentPath -Destination (Join-Path $stageDir (Split-Path -Leaf $documentPath)) -Force
}
Invoke-Dotnet @($packager, 'archive', '--source', $stageDir, '--output', $zipPath)

Invoke-Dotnet @(
    'publish', $setupProject,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', 'true',
    "-p:Version=$Version",
    "-p:PayloadZipPath=$payloadZip",
    '-o', $setupPublishDir,
    '--nologo', '-v', 'minimal'
)

$setupPublished = Join-Path $setupPublishDir 'TimeGuardSetup.exe'
if (-not (Test-Path -LiteralPath $setupPublished -PathType Leaf)) {
    throw "Не найден опубликованный установщик: $setupPublished"
}
Copy-Item -LiteralPath $setupPublished -Destination $setupExe -Force
if ((Get-Item -LiteralPath $setupExe).Length -le 0) {
    throw "Установщик пуст: $setupExe"
}
if (-not (Test-Path -LiteralPath $zipPath -PathType Leaf) -or (Get-Item -LiteralPath $zipPath).Length -le 0) {
    throw "Archive is not created or empty: $zipPath"
}

$setupName = Split-Path -Leaf $setupExe
$zipName = Split-Path -Leaf $zipPath
$setupHash = (Get-FileHash -LiteralPath $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()
$zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$checksumLines = @(
    "$setupHash  $setupName",
    "$zipHash  $zipName"
)
Set-Content -LiteralPath $checksumPath -Value $checksumLines -Encoding ASCII

Remove-Item -LiteralPath $stageDir -Recurse -Force
Remove-Item -LiteralPath $toolsStageDir -Recurse -Force

Write-Host "Установщик создан: $setupExe"
Write-Host "Архив создан:      $zipPath"
Write-Host "Checksums created: $checksumPath"
