param([switch]$Legacy)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Legacy) {
    & (Join-Path (Split-Path $root -Parent) 'agent\scripts\launch-ui.ps1')
    return
}
$installed = Join-Path $env:ProgramData 'ReliableScheduler\app'
$installedTray = Join-Path $installed 'tray\ReliableScheduler.Tray.exe'
$installedService = Join-Path $installed 'service\ReliableScheduler.Service.exe'
$packagedTray = Join-Path $root 'tray\ReliableScheduler.Tray.exe'
$packagedService = Join-Path $root 'service\ReliableScheduler.Service.exe'
$sourceTray = Join-Path $root 'src\ReliableScheduler.Tray\bin\Release\net10.0-windows\ReliableScheduler.Tray.exe'
$sourceService = Join-Path $root 'src\ReliableScheduler.Service\bin\Release\net10.0-windows\ReliableScheduler.Service.exe'
$installationType = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion').InstallationType
if ($installationType -eq 'Server Core') {
    $service = Get-Service ReliableScheduler -ErrorAction SilentlyContinue
    if (-not $service) { throw 'The service is not installed. Run Install.cmd first.' }
    if ($service.Status -ne 'Running') { Start-Service ReliableScheduler -ErrorAction Stop }
    Write-Host 'Reliable Scheduler service is running. Server Core has no local dashboard.'
    return
}

if (Test-Path $installedTray) {
    $trayExe = $installedTray
    $serviceExe = $installedService
} elseif (Test-Path $packagedTray) {
    $trayExe = $packagedTray
    $serviceExe = $packagedService
} else {
    if (-not (Test-Path $sourceTray) -or -not (Test-Path $sourceService)) {
        if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
            throw 'Install the .NET 10 SDK, or run Install.cmd on a machine with the SDK.'
        }
        Write-Host 'Building Reliable Scheduler...'
        dotnet build (Join-Path $root 'src\ReliableScheduler.Service') -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Service build failed.' }
        dotnet build (Join-Path $root 'src\ReliableScheduler.Tray') -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Tray build failed.' }
    }
    $trayExe = $sourceTray
    $serviceExe = $sourceService
}

if (-not (Test-Path $trayExe)) { throw "Tray app is missing: $trayExe" }

$service = Get-Service ReliableScheduler -ErrorAction SilentlyContinue
if ($service) {
    if ($service.Status -ne 'Running') {
        try { Start-Service ReliableScheduler -ErrorAction Stop }
        catch { throw 'The scheduler service could not start. Run Install.cmd as administrator to repair it.' }
    }
} elseif (-not (Get-Process ReliableScheduler.Service -ErrorAction SilentlyContinue)) {
    if (-not (Test-Path $serviceExe)) { throw "Scheduler service is missing: $serviceExe" }
    Start-Process -FilePath $serviceExe -WorkingDirectory (Split-Path -Parent $serviceExe) -WindowStyle Hidden | Out-Null
}

Start-Process -FilePath $trayExe -ArgumentList '--dashboard' -WorkingDirectory (Split-Path -Parent $trayExe) | Out-Null
Write-Host 'Reliable Scheduler opened.'
