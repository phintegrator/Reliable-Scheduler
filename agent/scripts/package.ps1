param([string]$OutputDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'dist\ReliableSchedulerClient'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$docs = Join-Path (Split-Path $root -Parent) 'docs'
$binary = & (Join-Path $PSScriptRoot 'build.ps1') -IncludeUI
New-Item -ItemType Directory -Path $OutputDir, (Join-Path $OutputDir 'scripts'), (Join-Path $OutputDir 'diagrams') -Force | Out-Null
Copy-Item -LiteralPath $binary -Destination (Join-Path $OutputDir 'reliable-scheduler-agent.exe') -Force
Copy-Item -LiteralPath (Join-Path (Split-Path $binary -Parent) 'ReliableScheduler.Tray.exe') -Destination (Join-Path $OutputDir 'ReliableScheduler.Tray.exe') -Force
foreach ($file in @('install.ps1', 'status.ps1', 'uninstall.ps1', 'launch-ui.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination (Join-Path $OutputDir 'scripts') -Force
}
Copy-Item -LiteralPath (Join-Path $root 'Launch.cmd') -Destination $OutputDir -Force
Copy-Item -LiteralPath $docs -Destination $OutputDir -Recurse -Force
foreach ($component in @('agent', 'desktop', 'web')) {
    $componentDocs = Join-Path $OutputDir $component
    New-Item -ItemType Directory -Path $componentDocs -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path (Split-Path $root -Parent) "$component\README.md") -Destination $componentDocs -Force
}
Copy-Item -LiteralPath (Join-Path $docs 'diagrams\agent-service.svg') -Destination (Join-Path $OutputDir 'diagrams\agent-service.svg') -Force
$installGuide = [IO.File]::ReadAllText((Join-Path $docs 'client-configuration.md'))
$installGuide = $installGuide.Replace('(diagrams/', '(docs/diagrams/').Replace('(web-agent.md', '(docs/web-agent.md')
[IO.File]::WriteAllText((Join-Path $OutputDir 'INSTALL.md'), $installGuide)
@'
# Reliable Scheduler Windows client

Keep ReliableScheduler.Tray.exe (WinForms client) and reliable-scheduler-agent.exe (Rust worker) in the same directory.

Double-click ReliableScheduler.Tray.exe or Launch.cmd to open the standalone client. The worker starts under the current user and keeps scheduled work running when the interface closes.

To install the service for unattended startup, open Administrator PowerShell in this directory:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/install.ps1 -LocalOnly
```

For a connected installation, use scripts/install.ps1 with -Url and enter the workspace execution key. Local jobs continue during outages and completed local outcomes are reported when connectivity returns.

See [installation and configuration](INSTALL.md), [desktop operation](docs/desktop.md), [reliability](docs/reliability-security.md), and the [full documentation and diagrams](docs/README.md). Source-code and development links in the full documentation apply to the repository checkout.
'@ | Set-Content -LiteralPath (Join-Path $OutputDir 'README.md') -Encoding UTF8
Write-Host "Agent package: $OutputDir"
