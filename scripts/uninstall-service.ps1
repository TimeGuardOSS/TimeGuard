<#
.SYNOPSIS
Stops and removes the TimeGuardSvc Windows service.

.DESCRIPTION
Removes the service registration only; %ProgramData%\TimeGuard is left intact.
Must be run from an elevated PowerShell session on Windows.
Not yet verified on a Windows VM.
#>
[CmdletBinding()]
param(
    [string]$ServiceName = 'TimeGuardSvc'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-Elevated {
    $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [System.Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not (Test-Elevated)) {
    throw 'Run this script from an elevated PowerShell session (Administrator).'
}

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($null -eq $service) {
    Write-Host "Service '$ServiceName' is not installed."
    return
}

$sc = Join-Path $env:SystemRoot 'System32\sc.exe'
if (-not (Test-Path -LiteralPath $sc -PathType Leaf)) {
    throw "sc.exe was not found at $sc."
}

if ([string]$service.Status -ne 'Stopped') {
    Stop-Service -Name $ServiceName -Force

    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        $current = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
        if ($null -eq $current -or [string]$current.Status -eq 'Stopped') {
            break
        }
        Start-Sleep -Milliseconds 500
    }

    $current = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($null -ne $current -and [string]$current.Status -ne 'Stopped') {
        throw "Service '$ServiceName' did not stop within 30 seconds (status: $($current.Status))."
    }
}

& $sc delete $ServiceName | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "sc.exe delete $ServiceName failed with exit code $LASTEXITCODE."
}

Write-Host "Service '$ServiceName' was removed. Data in %ProgramData%\TimeGuard was kept."
