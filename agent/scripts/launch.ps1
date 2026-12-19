param(
    [string]$Url = 'http://localhost:3000'
)

$ErrorActionPreference = 'Stop'
$binary = & (Join-Path $PSScriptRoot 'build.ps1')

$env:CADENCE_URL = $Url
if (-not $env:CADENCE_AGENT_KEY) {
    $secret = Read-Host 'Paste the workspace Agent execution API key' -AsSecureString
    $env:CADENCE_AGENT_KEY = [Net.NetworkCredential]::new('', $secret).Password
}
try {
    & $binary
    if ($LASTEXITCODE -ne 0) { throw "Agent exited with code $LASTEXITCODE." }
}
finally {
    Remove-Item Env:CADENCE_AGENT_KEY -ErrorAction SilentlyContinue
}
