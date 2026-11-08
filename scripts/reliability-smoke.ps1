# Creates temporary disabled jobs, runs them manually, verifies journal outcomes,
# and deletes the jobs. Existing schedules and pause state are not changed.
$ErrorActionPreference = 'Stop'
$created = [System.Collections.Generic.List[string]]::new()

function Send-Request([string]$command, $payload = $null) {
    $pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', 'ReliableScheduler', [System.IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect(5000)
        $request = @{ id = [guid]::NewGuid().ToString(); command = $command }
        if ($null -ne $payload) { $request.payload = $payload }
        $bytes = [Text.Encoding]::UTF8.GetBytes(($request | ConvertTo-Json -Depth 20 -Compress) + "`n")
        $pipe.Write($bytes, 0, $bytes.Length)
        $pipe.Flush()
        $reader = [IO.StreamReader]::new($pipe)
        $response = $reader.ReadLine() | ConvertFrom-Json
        if (-not $response.ok) { throw "$command failed: $($response.error)" }
        return $response.data
    } finally { $pipe.Dispose() }
}

function Test-Run([string]$label, [string]$arguments, [int]$timeout, [int]$retries, [int]$expected) {
    $id = [guid]::NewGuid().ToString()
    $created.Add($id)
    $job = @{
        id = $id; name = "Reliability smoke $label $id"; enabled = $false
        schedule = [ordered]@{ '$type' = 'once'; atUtc = [DateTimeOffset]::UtcNow.AddDays(1).ToString('O') }
        exePath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
        arguments = $arguments; workingDirectory = $env:TEMP
        timeoutSeconds = $timeout; retryAttempts = $retries; retryDelaySeconds = 1
        catchUp = 0
    }
    $null = Send-Request 'save-job' $job
    $null = Send-Request 'run-now' @{ jobId = $id }
    $deadline = [DateTime]::UtcNow.AddSeconds(25)
    do {
        Start-Sleep -Milliseconds 250
        $runs = @(Send-Request 'get-runs' @{ jobId = $id; limit = 10 })
        $finished = @($runs | Where-Object { $_.status -ne 0 })
        if ($finished.Count -ge ($retries + 1)) { break }
    } while ([DateTime]::UtcNow -lt $deadline)
    $statuses = @($runs | ForEach-Object { $_.status })
    if ($finished.Count -lt ($retries + 1) -or $finished[0].status -ne $expected) {
        throw "$label expected $expected, got $($statuses -join ',')"
    }
    Write-Output "$label PASS: $($statuses -join ',')"
}

function Test-ScheduledRun {
    $id = [guid]::NewGuid().ToString()
    $created.Add($id)
    $job = @{
        id = $id; name = "Reliability smoke scheduled $id"; enabled = $true
        schedule = [ordered]@{ '$type' = 'once'; atUtc = [DateTimeOffset]::UtcNow.AddSeconds(2).ToString('O') }
        exePath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
        arguments = '-NoProfile -Command "exit 0"'; workingDirectory = $env:TEMP
        timeoutSeconds = 10; retryAttempts = 0; retryDelaySeconds = 1; catchUp = 0
    }
    $null = Send-Request 'save-job' $job
    $deadline = [DateTime]::UtcNow.AddSeconds(25)
    do {
        Start-Sleep -Milliseconds 500
        $runs = @(Send-Request 'get-runs' @{ jobId = $id; limit = 10 })
        if (@($runs | Where-Object { $_.status -eq 1 }).Count -gt 0) {
            Write-Output 'scheduled once PASS: run recorded after due time'
            return
        }
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'scheduled once failed: no successful run within 25 seconds'
}

try {
    $ping = Send-Request 'ping'
    Write-Output "IPC PASS: mode=$($ping.mode), paused=$($ping.paused), jobs=$($ping.jobCount)"
    Test-Run 'success' '-NoProfile -Command "exit 0"' 10 0 1
    Test-Run 'retry' '-NoProfile -Command "exit 7"' 10 1 2
    Test-Run 'timeout' '-NoProfile -Command "Start-Sleep -Seconds 5"' 1 0 3
    Test-ScheduledRun
} finally {
    foreach ($id in $created) {
        try { $null = Send-Request 'delete-job' @{ jobId = $id } } catch { Write-Warning $_ }
    }
}
