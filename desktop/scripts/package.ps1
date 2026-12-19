# Run on a build machine with the .NET 10 SDK. The resulting folder can be
# copied to Windows Server 2016 x64 and installed without .NET on the server.
param([string]$OutputDir)

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path -Parent $PSScriptRoot) -Parent
$package = Join-Path $root 'agent\scripts\package.ps1'
if ($OutputDir) { & $package -OutputDir $OutputDir } else { & $package }
