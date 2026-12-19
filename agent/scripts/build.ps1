param([switch]$IncludeUI)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$cargoPath = Join-Path $env:USERPROFILE '.cargo\bin\cargo.exe'
$rustupPath = Join-Path $env:USERPROFILE '.cargo\bin\rustup.exe'
if (-not (Test-Path -LiteralPath $cargoPath)) {
    $cargoPath = (Get-Command cargo -ErrorAction Stop).Source
    $rustupPath = (Get-Command rustup -ErrorAction Stop).Source
}

# Include compiler paths installed since the current terminal was opened.
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' +
    [Environment]::GetEnvironmentVariable('Path', 'User') + ';' + $env:Path
$toolchain = @()
if ($env:OS -eq 'Windows_NT') {
    $installed = & $rustupPath toolchain list
    if (($installed -match '^stable-x86_64-pc-windows-gnullvm') -and (Get-Command clang -ErrorAction SilentlyContinue)) {
        $toolchain = @('+stable-x86_64-pc-windows-gnullvm')
    }
}

$manifest = Join-Path $root 'Cargo.toml'
& $cargoPath @toolchain build --release --locked --manifest-path $manifest --bin reliable-scheduler-agent | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Rust agent build failed.' }
$release = Join-Path $root 'target\release'
if ($IncludeUI) {
    $project = Join-Path (Split-Path $root -Parent) 'desktop\src\ReliableScheduler.Tray\ReliableScheduler.Tray.csproj'
    $publish = Join-Path $root 'target\client'
    & dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $publish | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'C# desktop client publish failed.' }
    Copy-Item -LiteralPath (Join-Path $publish 'ReliableScheduler.Tray.exe') -Destination (Join-Path $release 'ReliableScheduler.Tray.exe') -Force
}
Write-Output (Join-Path $release 'reliable-scheduler-agent.exe')
