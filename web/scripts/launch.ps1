param([int]$Port = 3000)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    if (-not (Test-Path -LiteralPath 'node_modules')) {
        npm ci
        if ($LASTEXITCODE -ne 0) { throw 'Dependency installation failed.' }
    }
    npm run db:push
    if ($LASTEXITCODE -ne 0) { throw 'Database setup failed.' }
    npm run dev -- --host 127.0.0.1 --port $Port
}
finally {
    Pop-Location
}
