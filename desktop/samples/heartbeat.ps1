# Sample job for ReliableScheduler.
# Appends a numbered heartbeat line to heartbeat.log next to this script and
# echoes it to stdout (which the scheduler captures into the run's log file).
# Exit code 0 = Success in the dashboard.

$logFile = Join-Path $PSScriptRoot 'heartbeat.log'

$count = 0
if (Test-Path $logFile) {
    $count = (Get-Content $logFile | Where-Object { $_ -match 'Heartbeat #' } | Measure-Object).Count
}
$count++

$now = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
$line = "Heartbeat #$count at $now - the scheduler ran me $count time(s)"

Add-Content -Path $logFile -Value $line
Write-Output $line
Write-Output "stdout is captured by the scheduler; see this run's log file via History."
exit 0
