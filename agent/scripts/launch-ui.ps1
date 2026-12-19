param(
    [switch]$Standalone,
    [string]$StateDir
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$service = Get-Service -Name ReliableSchedulerAgent -ErrorAction SilentlyContinue
$installed = Join-Path $env:ProgramData 'ReliableSchedulerAgent\ReliableScheduler.Tray.exe'
$packaged = Join-Path $root 'ReliableScheduler.Tray.exe'
if ($service -and -not $Standalone) {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        Start-Process -FilePath powershell.exe -Verb RunAs -WindowStyle Hidden -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '"')
        return
    }
    if (-not (Test-Path -LiteralPath $installed)) { throw 'The installed service has no UI. Run the agent installer without -ServiceOnly.' }
    Start-Process -FilePath $installed
    return
}

$ui = if (Test-Path -LiteralPath $packaged) {
    $packaged
} else {
    $binary = & (Join-Path $PSScriptRoot 'build.ps1') -IncludeUI
    Join-Path (Split-Path $binary -Parent) 'ReliableScheduler.Tray.exe'
}
$arguments = @('--standalone')
if ($StateDir) {
    $env:RELIABLE_SCHEDULER_STATE = [IO.Path]::GetFullPath($StateDir)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $digest = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($env:RELIABLE_SCHEDULER_STATE.ToUpperInvariant()))).Replace('-', '') }
    finally { $sha.Dispose() }
    $env:RELIABLE_SCHEDULER_PIPE = 'ReliableSchedulerAgent-' + $digest.Substring(0, 24)
}
Start-Process -FilePath $ui -ArgumentList $arguments
