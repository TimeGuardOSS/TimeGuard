<#
.SYNOPSIS
Installs TimeGuardSvc as an automatically starting Windows service under LocalSystem.

.DESCRIPTION
Registers the service, configures crash recovery and starts it by default.
Must be run from an elevated PowerShell session on Windows.
Not yet verified on a Windows VM.

.PARAMETER BinaryPath
Full path to TimeGuardSvc.exe. Defaults to the published win-x64 output of TimeGuard.Service.
#>
[CmdletBinding()]
param(
    [string]$ServiceName = 'TimeGuardSvc',
    [string]$DisplayName = 'TimeGuard Service',
    [string]$Description = 'TimeGuard parental control service.',
    [string]$BinaryPath = '',
    [switch]$NoStart
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-Elevated {
    $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [System.Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Invoke-Sc {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    & $sc @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "sc.exe $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

if (-not (Test-Elevated)) {
    throw 'Run this script from an elevated PowerShell session (Administrator).'
}

if ([string]::IsNullOrWhiteSpace($BinaryPath)) {
    $BinaryPath = Join-Path $PSScriptRoot '..\src\TimeGuard.Service\bin\Release\net10.0-windows\win-x64\publish\TimeGuardSvc.exe'
}

$BinaryPath = [System.IO.Path]::GetFullPath($BinaryPath)
if (-not (Test-Path -LiteralPath $BinaryPath -PathType Leaf)) {
    throw "Service executable was not found: $BinaryPath. Publish TimeGuard.Service first or pass -BinaryPath."
}

if ($null -ne (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)) {
    throw "Service '$ServiceName' is already installed. Run uninstall-service.ps1 first."
}

$sc = Join-Path $env:SystemRoot 'System32\sc.exe'
if (-not (Test-Path -LiteralPath $sc -PathType Leaf)) {
    throw "sc.exe was not found at $sc."
}

New-Service -Name $ServiceName -BinaryPathName "`"$BinaryPath`"" -DisplayName $DisplayName -StartupType Automatic | Out-Null

# Set the account and startup explicitly so they do not depend on PowerShell defaults.
# Recovery after a crash or failed start: restart after 5 s, 10 s, 30 s, 60 s, 120 s,
# then every 300 s. SCM repeats the last action indefinitely when a service fails more
# times than there are actions, so recovery is not exhausted after three attempts;
# reset the failure counter after one day.
Invoke-Sc @('config', $ServiceName, 'start=', 'auto', 'obj=', 'LocalSystem')
Invoke-Sc @('description', $ServiceName, $Description)
Invoke-Sc @(
    'failure', $ServiceName, 'reset=', '86400', 'actions=',
    'restart/5000/restart/10000/restart/30000/restart/60000/restart/120000/restart/300000'
)
Invoke-Sc @('failureflag', $ServiceName, '1')

if (-not $NoStart) {
    Start-Service -Name $ServiceName
    $service = Get-Service -Name $ServiceName
    Write-Host "Service '$ServiceName' is installed and started. Status: $($service.Status); account: LocalSystem."
}
else {
    Write-Host "Service '$ServiceName' is installed (automatic startup, crash recovery enabled, account: LocalSystem). Not started (-NoStart)."
}
