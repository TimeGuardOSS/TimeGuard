# Общие функции установщика и деинсталлятора TimeGuard.
# Рассчитан на Windows PowerShell 5.1.

function Get-TimeGuardServiceName {
    return 'TimeGuardSvc'
}

function Get-TimeGuardInstallDirectory {
    if ([string]::IsNullOrWhiteSpace($env:ProgramFiles)) {
        throw 'Переменная окружения ProgramFiles не задана.'
    }

    return [System.IO.Path]::GetFullPath((Join-Path $env:ProgramFiles 'TimeGuard'))
}

function Get-TimeGuardDataDirectory {
    if ([string]::IsNullOrWhiteSpace($env:ProgramData)) {
        throw 'Переменная окружения ProgramData не задана.'
    }

    return [System.IO.Path]::GetFullPath((Join-Path $env:ProgramData 'TimeGuard'))
}

function Get-TimeGuardStartMenuShortcutPath {
    if ([string]::IsNullOrWhiteSpace($env:ProgramData)) {
        throw 'Переменная окружения ProgramData не задана.'
    }

    return Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\TimeGuard.lnk'
}

function Get-TimeGuardDesktopShortcutPath {
    if ([string]::IsNullOrWhiteSpace($env:PUBLIC)) {
        throw 'Переменная окружения PUBLIC не задана.'
    }

    return Join-Path $env:PUBLIC 'Desktop\TimeGuard.lnk'
}

function Get-TimeGuardServiceSddl {
    # SYSTEM и Administrators — полный доступ; Builtin Users, Interactive Users
    # и Service Users — только чтение статуса/конфигурации и Read Control.
    # Прав на запуск (RP), остановку (WP), паузу (DT), изменение конфигурации (DC),
    # удаление (SD), смену DACL/владельца (WD/WO) у обычных пользователей нет.
    return 'D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;BU)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)'
}

function Assert-Administrator {
    $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [System.Security.Principal.WindowsPrincipal]::new($identity)
    if (-not $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Запустите скрипт из консоли с правами администратора.'
    }
}

function Get-ScExecutablePath {
    $sc = Join-Path $env:SystemRoot 'System32\sc.exe'
    if (-not (Test-Path -LiteralPath $sc -PathType Leaf)) {
        throw "sc.exe не найден: $sc"
    }

    return $sc
}

function Invoke-Sc {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    $sc = Get-ScExecutablePath
    & $sc @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "sc.exe $($Arguments -join ' ') завершился с кодом $LASTEXITCODE."
    }
}

function Test-TimeGuardServiceExists {
    param(
        [string]$ServiceName = (Get-TimeGuardServiceName)
    )

    return $null -ne (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)
}

function Stop-TimeGuardService {
    param(
        [string]$ServiceName = (Get-TimeGuardServiceName)
    )

    $service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        return
    }

    if ([string]$service.Status -eq 'Stopped') {
        return
    }

    Stop-Service -Name $ServiceName -Force
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        $current = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
        if ($null -eq $current -or [string]$current.Status -eq 'Stopped') {
            return
        }
        Start-Sleep -Milliseconds 500
    }

    $current = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($null -ne $current -and [string]$current.Status -ne 'Stopped') {
        throw "Служба '$ServiceName' не остановилась за 30 секунд (состояние: $($current.Status))."
    }
}

function Start-TimeGuardService {
    param(
        [string]$ServiceName = (Get-TimeGuardServiceName)
    )

    Start-Service -Name $ServiceName
    $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline) {
        $service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
        if ($null -ne $service -and [string]$service.Status -eq 'Running') {
            return
        }
        Start-Sleep -Milliseconds 500
    }

    throw "Служба '$ServiceName' не перешла в состояние Running за 90 секунд."
}

function Remove-TimeGuardService {
    param(
        [string]$ServiceName = (Get-TimeGuardServiceName)
    )

    if (-not (Test-TimeGuardServiceExists -ServiceName $ServiceName)) {
        return
    }

    Invoke-Sc @('delete', $ServiceName)
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline) {
        if (-not (Test-TimeGuardServiceExists -ServiceName $ServiceName)) {
            return
        }
        Start-Sleep -Milliseconds 500
    }

    if (Test-TimeGuardServiceExists -ServiceName $ServiceName) {
        throw "Служба '$ServiceName' не удалена из SCM за 15 секунд."
    }
}

function Set-TimeGuardServiceRecovery {
    param(
        [string]$ServiceName = (Get-TimeGuardServiceName)
    )

    # Перезапуск через 5, 10, 30, 60, 120 и 300 с; SCM повторяет последнее действие
    # бессрочно, если сбоев больше, чем действий в списке, поэтому восстановление
    # не исчерпывается после трёх неудачных попыток.
    Invoke-Sc @(
        'failure', $ServiceName, 'reset=', '86400', 'actions=',
        'restart/5000/restart/10000/restart/30000/restart/60000/restart/120000/restart/300000'
    )
    Invoke-Sc @('failureflag', $ServiceName, '1')
}

function Set-TimeGuardServiceDacl {
    param(
        [string]$ServiceName = (Get-TimeGuardServiceName)
    )

    Invoke-Sc @('sdset', $ServiceName, (Get-TimeGuardServiceSddl))
}

function Register-TimeGuardService {
    param(
        [Parameter(Mandatory = $true)]
        [string]$BinaryPath,
        [string]$ServiceName = (Get-TimeGuardServiceName)
    )

    New-Service -Name $ServiceName -BinaryPathName "`"$BinaryPath`"" -DisplayName 'TimeGuard Service' -StartupType Automatic | Out-Null
    Invoke-Sc @('config', $ServiceName, 'start=', 'auto', 'obj=', 'LocalSystem')
    Invoke-Sc @('description', $ServiceName, 'TimeGuard parental control service.')
    Set-TimeGuardServiceRecovery -ServiceName $ServiceName
    Set-TimeGuardServiceDacl -ServiceName $ServiceName
}

function Set-TimeGuardInstallAcl {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $icacls = Join-Path $env:SystemRoot 'System32\icacls.exe'
    if (-not (Test-Path -LiteralPath $icacls -PathType Leaf)) {
        throw "icacls.exe не найден: $icacls"
    }

    & $icacls $Path '/inheritance:r' '/grant:r' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Не удалось задать ACL каталога '$Path' (icacls, код $LASTEXITCODE)."
    }

    $children = Join-Path $Path '*'
    & $icacls $children '/reset' '/T' '/C' | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Не удалось применить ACL к файлам каталога '$Path' (icacls, код $LASTEXITCODE)."
    }
}

function New-TimeGuardShortcut {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ShortcutPath,
        [Parameter(Mandatory = $true)]
        [string]$TargetPath,
        [string]$Arguments = '',
        [string]$WorkingDirectory = '',
        [string]$Description = ''
    )

    $parent = Split-Path -Parent $ShortcutPath
    if (-not (Test-Path -LiteralPath $parent -PathType Container)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $null
    try {
        $shortcut = $shell.CreateShortcut($ShortcutPath)
        $shortcut.TargetPath = $TargetPath
        $shortcut.Arguments = $Arguments
        if (-not [string]::IsNullOrWhiteSpace($WorkingDirectory)) {
            $shortcut.WorkingDirectory = $WorkingDirectory
        }
        $shortcut.IconLocation = "$TargetPath,0"
        if (-not [string]::IsNullOrWhiteSpace($Description)) {
            $shortcut.Description = $Description
        }
        $shortcut.Save()
    }
    finally {
        if ($null -ne $shortcut) {
            [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($shortcut)
        }
        [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($shell)
    }
}

function Remove-TimeGuardShortcut {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ShortcutPath
    )

    if (Test-Path -LiteralPath $ShortcutPath -PathType Leaf) {
        Remove-Item -LiteralPath $ShortcutPath -Force
    }
}

function Stop-TimeGuardAgentProcesses {
    param(
        [Parameter(Mandatory = $true)]
        [string]$InstallDirectory
    )

    $expectedPath = [System.IO.Path]::GetFullPath((Join-Path $InstallDirectory 'TimeGuard.App.exe'))
    $processes = @(Get-Process -Name 'TimeGuard.App' -ErrorAction SilentlyContinue)
    foreach ($process in $processes) {
        $path = $null
        try {
            $path = $process.Path
        }
        catch {
            $path = $null
        }

        if ([string]::IsNullOrWhiteSpace($path)) {
            continue
        }

        $actualPath = [System.IO.Path]::GetFullPath($path)
        if (-not [string]::Equals($actualPath, $expectedPath, [System.StringComparison]::OrdinalIgnoreCase)) {
            continue
        }

        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        Wait-Process -Id $process.Id -Timeout 10 -ErrorAction SilentlyContinue
    }
}

function Remove-TimeGuardDataDirectory {
    $dataDir = Get-TimeGuardDataDirectory
    $expected = [System.IO.Path]::GetFullPath((Join-Path $env:ProgramData 'TimeGuard'))
    if (-not [string]::Equals($dataDir, $expected, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Отказ удаления данных: путь '$dataDir' не совпадает с ожидаемым '$expected'."
    }

    if (Test-Path -LiteralPath $dataDir -PathType Container) {
        Remove-Item -LiteralPath $dataDir -Recurse -Force
    }
}
