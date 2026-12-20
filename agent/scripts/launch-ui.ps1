param(
    [switch]$Standalone,
    [string]$StateDir
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$service = Get-Service -Name ReliableSchedulerAgent -ErrorAction SilentlyContinue
$installed = Join-Path $env:ProgramData 'ReliableSchedulerAgent\ReliableScheduler.Tray.exe'
$packaged = Join-Path $root 'ReliableScheduler.Tray.exe'
$repoProject = Join-Path (Split-Path $root -Parent) 'desktop\src\ReliableScheduler.Tray\ReliableScheduler.Tray.csproj'
$useService = [bool]($service -and -not $Standalone)
if ($useService) {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        Start-Process -FilePath powershell.exe -Verb RunAs -WindowStyle Hidden -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '"')
        return
    }
}

# Launched from Program Files/Start Menu with only an installed UI available.
if ($useService -and -not (Test-Path -LiteralPath $packaged) -and -not (Test-Path -LiteralPath $repoProject)) {
    if (-not (Test-Path -LiteralPath $installed)) { throw 'The installed service has no UI. Run the agent installer without -ServiceOnly.' }
    Start-Process -FilePath $installed
    return
}

$ui = if (Test-Path -LiteralPath $packaged) {
    $packaged
} else {
    # Repository and package launches always use a freshly built client so source/package UI changes are never hidden by an older installed copy.
    $binary = & (Join-Path $PSScriptRoot 'build.ps1') -IncludeUI
    Join-Path (Split-Path $binary -Parent) 'ReliableScheduler.Tray.exe'
}
$arguments = if ($useService) { $null } else { @('--standalone') }
if ($StateDir) {
    $env:RELIABLE_SCHEDULER_STATE = [IO.Path]::GetFullPath($StateDir)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $digest = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($env:RELIABLE_SCHEDULER_STATE.ToUpperInvariant()))).Replace('-', '') }
    finally { $sha.Dispose() }
    $env:RELIABLE_SCHEDULER_PIPE = 'ReliableSchedulerAgent-' + $digest.Substring(0, 24)
}
if ($arguments) {
    Start-Process -FilePath $ui -ArgumentList $arguments
} else {
    Start-Process -FilePath $ui
}
