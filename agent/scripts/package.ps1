param([string]$OutputDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'dist\ReliableSchedulerClient'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$binary = & (Join-Path $PSScriptRoot 'build.ps1') -IncludeUI
New-Item -ItemType Directory -Path $OutputDir, (Join-Path $OutputDir 'scripts'), (Join-Path $OutputDir 'diagrams') -Force | Out-Null
Copy-Item -LiteralPath $binary -Destination (Join-Path $OutputDir 'reliable-scheduler-agent.exe') -Force
Copy-Item -LiteralPath (Join-Path (Split-Path $binary -Parent) 'ReliableScheduler.Tray.exe') -Destination (Join-Path $OutputDir 'ReliableScheduler.Tray.exe') -Force
foreach ($file in @('install.ps1', 'status.ps1', 'uninstall.ps1', 'launch-ui.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination (Join-Path $OutputDir 'scripts') -Force
}
Copy-Item -LiteralPath (Join-Path $root 'Launch.cmd') -Destination $OutputDir -Force
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination $OutputDir -Force
Copy-Item -LiteralPath (Join-Path (Split-Path $root -Parent) 'docs\client-configuration.md') -Destination (Join-Path $OutputDir 'INSTALL.md') -Force
Copy-Item -LiteralPath (Join-Path (Split-Path $root -Parent) 'docs\diagrams\agent-service.svg') -Destination (Join-Path $OutputDir 'diagrams\agent-service.svg') -Force
Write-Host "Agent package: $OutputDir"
