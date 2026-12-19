param()
$ErrorActionPreference = 'Stop'
$name = 'ReliableSchedulerAgent'
$service = Get-CimInstance Win32_Service -Filter "Name='$name'"
if (-not $service) {
    Write-Host 'Agent service is not installed.'
    return
}
$settings = Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Services\$name"
$service | Select-Object Name, State, StartMode, StartName, ProcessId,
    @{ Name = 'DelayedAutoStart'; Expression = { $settings.DelayedAutoStart -eq 1 } },
    @{ Name = 'RecoverOnNonCrashFailure'; Expression = { $settings.FailureActionsOnNonCrashFailures -eq 1 } }
sc.exe qfailure $name
if ($LASTEXITCODE -ne 0) { throw 'Could not query recovery configuration.' }
$root = Join-Path $env:ProgramData 'ReliableSchedulerAgent'
$log = Join-Path $root 'logs\agent.log'
if (Test-Path -LiteralPath $log) {
    Get-Content -LiteralPath $log -Tail 30
}
