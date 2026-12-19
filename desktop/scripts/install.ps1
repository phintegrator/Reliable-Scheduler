# Installs ReliableScheduler: publishes binaries, registers the Windows Service
# (delayed auto-start + restart-on-crash recovery), starts it, and registers the
# tray app to start with Windows.
#
# Run with Install.cmd or from PowerShell:  .\install.ps1
#   -SkipBuild      reuse previously published binaries
#   -InstallDir     target directory (default: %ProgramData%\ReliableScheduler\app)
param(
    [string]$InstallDir = "$env:ProgramData\ReliableScheduler\app",
    [switch]$SkipBuild,
    [switch]$ServiceOnly,
    [switch]$Legacy
)

$ErrorActionPreference = "Stop"
if (-not $Legacy) {
    & (Join-Path $PSScriptRoot 'install-client.ps1') -ServiceOnly:$ServiceOnly
    return
}
$root = Split-Path -Parent $PSScriptRoot
$windows = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
if ([int]$windows.CurrentBuildNumber -lt 14393) {
    throw 'Reliable Scheduler requires Windows Server 2016 / Windows 10 version 1607 or newer.'
}
if ($windows.InstallationType -eq 'Server Core') { $ServiceOnly = $true }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -InstallDir `"$InstallDir`""
    if ($SkipBuild) { $arguments += " -SkipBuild" }
    if ($ServiceOnly) { $arguments += " -ServiceOnly" }
    $arguments += " -Legacy"
    Write-Host "Requesting administrator access to install the Windows service..."
    $elevated = Start-Process powershell.exe -Verb RunAs -ArgumentList $arguments -Wait -PassThru
    exit $elevated.ExitCode
}

$packageRoot = if (Test-Path (Join-Path $root 'service\ReliableScheduler.Service.exe')) { $root } else { $null }
$staging = if ($packageRoot) { $packageRoot } else {
    Join-Path ([IO.Path]::GetTempPath()) ("ReliableScheduler-install-" + [guid]::NewGuid().ToString("N"))
}

if (-not $SkipBuild) {
    if (-not $packageRoot -and -not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw "The .NET 10 SDK is required to build this source checkout. Install it, then run Install.cmd again."
    }
    if (-not $packageRoot) { New-Item -ItemType Directory -Path $staging -Force | Out-Null }
    try {
        if (-not $packageRoot) {
            Write-Host "Publishing service to staging..."
            dotnet publish "$root\src\ReliableScheduler.Service" -c Release -r win-x64 --self-contained true -o "$staging\service"
            if ($LASTEXITCODE -ne 0) { throw "service publish failed" }
            if (-not $ServiceOnly) {
                Write-Host "Publishing tray app to staging..."
                dotnet publish "$root\src\ReliableScheduler.Tray" -c Release -r win-x64 --self-contained true -o "$staging\tray"
                if ($LASTEXITCODE -ne 0) { throw "tray publish failed" }
            }
        }

        $previous = Get-Service ReliableScheduler -ErrorAction SilentlyContinue
        if ($previous) {
            Write-Host "Stopping previous service..."
            if ($previous.Status -ne 'Stopped') {
                Stop-Service ReliableScheduler -ErrorAction Stop
                $previous.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
            }
        }

        # A development console instance uses the same pipe and database. Stop only
        # instances launched from this checkout before starting the installed service.
        $sourceRoot = [IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
        Get-Process ReliableScheduler.Service -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -and $_.Path.StartsWith($sourceRoot, [StringComparison]::OrdinalIgnoreCase) } |
            Stop-Process -ErrorAction Stop

        # Close the installed tray before replacing its executable. A source-checkout
        # tray is left alone; the single-instance launcher can reopen it afterward.
        $installedRoot = [IO.Path]::GetFullPath($InstallDir).TrimEnd('\') + '\'
        Get-Process ReliableScheduler.Tray -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -and $_.Path.StartsWith($installedRoot, [StringComparison]::OrdinalIgnoreCase) } |
            Stop-Process -ErrorAction Stop

        New-Item -ItemType Directory -Path "$InstallDir\service" -Force | Out-Null
        Copy-Item -Path "$staging\service\*" -Destination "$InstallDir\service" -Recurse -Force
        if (-not $ServiceOnly) {
            if (-not (Test-Path "$staging\tray\ReliableScheduler.Tray.exe")) { throw 'Tray app missing from package.' }
            New-Item -ItemType Directory -Path "$InstallDir\tray" -Force | Out-Null
            Copy-Item -Path "$staging\tray\*" -Destination "$InstallDir\tray" -Recurse -Force
        }
    }
    finally {
        if (-not $packageRoot) {
            $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
            $stagingFull = [IO.Path]::GetFullPath($staging)
            if ($stagingFull.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
                Remove-Item -LiteralPath $stagingFull -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }
}

$svcExe  = Join-Path $InstallDir "service\ReliableScheduler.Service.exe"
$trayExe = Join-Path $InstallDir "tray\ReliableScheduler.Tray.exe"
if (-not (Test-Path $svcExe))  { throw "service exe not found: $svcExe (build first or drop -SkipBuild)" }
if (-not $ServiceOnly -and -not (Test-Path $trayExe)) { throw "tray exe not found: $trayExe" }

# Stop the existing registration before reconfiguring it.
if ($SkipBuild) {
    $previous = Get-Service ReliableScheduler -ErrorAction SilentlyContinue
    if ($previous) {
        if ($previous.Status -ne 'Stopped') {
            Stop-Service ReliableScheduler
            $previous.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
        }
    }
}

Write-Host "Registering service..."
if (Get-Service ReliableScheduler -ErrorAction SilentlyContinue) {
    $null = sc.exe config ReliableScheduler binPath= "`"$svcExe`"" start= delayed-auto DisplayName= "Reliable Scheduler"
} else {
    $null = sc.exe create ReliableScheduler binPath= "`"$svcExe`"" start= delayed-auto DisplayName= "Reliable Scheduler"
}
if ($LASTEXITCODE -ne 0) { throw "service registration failed (exit $LASTEXITCODE)" }

$null = sc.exe description ReliableScheduler "Reliable scheduled-job runner: durable journal, catch-up of missed runs, retries, timeouts, tray dashboard."
$null = sc.exe failure ReliableScheduler reset= 86400 actions= restart/60000/restart/60000/restart/60000
if ($LASTEXITCODE -ne 0) { throw "service recovery configuration failed (exit $LASTEXITCODE)" }
# Apply recovery actions to service failures as well as unexpected process exits.
$null = sc.exe failureflag ReliableScheduler 1
if ($LASTEXITCODE -ne 0) { throw "service recovery flag configuration failed (exit $LASTEXITCODE)" }
$null = sc.exe start ReliableScheduler
if ($LASTEXITCODE -ne 0) { throw "service start failed (exit $LASTEXITCODE)" }

$registered = Get-Service ReliableScheduler -ErrorAction Stop
$registered.WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
$registered.Refresh()
if ($registered.Status -ne 'Running' -or $registered.StartType -ne 'Automatic') {
    throw "Service verification failed: status=$($registered.Status), startup=$($registered.StartType)"
}
$delayed = (Get-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Services\ReliableScheduler' -Name DelayedAutoStart -ErrorAction Stop).DelayedAutoStart
if ($delayed -ne 1) { throw "Service verification failed: delayed automatic startup is not enabled" }
Write-Host "Verified service is running with delayed automatic startup."

if (-not $ServiceOnly) {
    # Tray app autostart for the current user; --dashboard opens the dashboard at sign-in.
    Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" `
        -Name "ReliableSchedulerTray" -Value "`"$trayExe`" --dashboard"

    $shortcutPath = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Reliable Scheduler.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $trayExe
    $shortcut.Arguments = '--dashboard'
    $shortcut.WorkingDirectory = Split-Path -Parent $trayExe
    $shortcut.IconLocation = "$trayExe,0"
    $shortcut.Save()
} else {
    Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'ReliableSchedulerTray' -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Reliable Scheduler.lnk') -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "Installed:"
Write-Host "  service : ReliableScheduler (delayed auto-start, crash restart) -> $svcExe"
if (-not $ServiceOnly) { Write-Host "  tray    : autostarts on next sign-in -> $trayExe" }
Write-Host "  journal : $env:ProgramData\ReliableScheduler\scheduler.db"
Write-Host "  logs    : $env:ProgramData\ReliableScheduler\logs"
Write-Host ""
if ($ServiceOnly) { Write-Host 'Server Core: service installed without a local dashboard.' }
else { Write-Host "Open it from Start > Reliable Scheduler, or use Launch.cmd in this checkout." }
