# Run on a build machine with the .NET 10 SDK. The resulting folder can be
# copied to Windows Server 2016 x64 and installed without .NET on the server.
param(
    [string]$OutputDir = "$(Split-Path -Parent $PSScriptRoot)\dist\ReliableScheduler"
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
New-Item -ItemType Directory -Path $OutputDir, (Join-Path $OutputDir 'scripts') -Force | Out-Null

dotnet publish (Join-Path $root 'src\ReliableScheduler.Service') -c Release -r win-x64 --self-contained true -o (Join-Path $OutputDir 'service')
if ($LASTEXITCODE -ne 0) { throw 'Service publish failed.' }
dotnet publish (Join-Path $root 'src\ReliableScheduler.Tray') -c Release -r win-x64 --self-contained true -o (Join-Path $OutputDir 'tray')
if ($LASTEXITCODE -ne 0) { throw 'Tray publish failed.' }

Copy-Item (Join-Path $root 'Install.cmd') $OutputDir -Force
Copy-Item (Join-Path $root 'Launch.cmd') $OutputDir -Force
Copy-Item (Join-Path $root 'README.md') $OutputDir -Force
Copy-Item (Join-Path $root 'scripts\install.ps1') (Join-Path $OutputDir 'scripts') -Force
Copy-Item (Join-Path $root 'scripts\launch.ps1') (Join-Path $OutputDir 'scripts') -Force
Copy-Item (Join-Path $root 'scripts\send-ipc.ps1') (Join-Path $OutputDir 'scripts') -Force
Write-Host "Package ready: $OutputDir"
