#Requires -RunAsAdministrator
param([Parameter(Mandatory)][string]$Package,[Parameter(Mandatory)][string]$Log)
$ErrorActionPreference='Stop'
Start-Transcript -LiteralPath $Log -Force | Out-Null
function Send-Request([string]$Command,$Payload=$null) {
    $pipe=[System.IO.Pipes.NamedPipeClientStream]::new('.','ReliableSchedulerAgent',[System.IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect(5000)
        $id=[guid]::NewGuid().ToString()
        $request=@{id=$id;command=$Command;payload=$Payload}
        $bytes=[Text.Encoding]::UTF8.GetBytes(($request|ConvertTo-Json -Depth 15 -Compress)+"`n")
        $pipe.Write($bytes,0,$bytes.Length); $pipe.Flush()
        $reader=[IO.StreamReader]::new($pipe,[Text.Encoding]::UTF8)
        $line=$reader.ReadLine()
        if(-not $line){throw "No response to $Command"}
        $response=$line|ConvertFrom-Json
        if($response.id -ne $id -or -not $response.ok){throw "IPC $Command failed: $($response.error)"}
        return $response.data
    } finally { $pipe.Dispose() }
}
function Wait-Ready {
    $deadline=[DateTime]::UtcNow.AddSeconds(55)
    do {
        try { $ping=Send-Request ping; if($ping.mode -eq 'Service'){return $ping} } catch {}
        Start-Sleep -Milliseconds 500
    } while([DateTime]::UtcNow -lt $deadline)
    throw 'Service heartbeat did not become ready'
}
try {
    if (Get-Service ReliableSchedulerAgent -ErrorAction SilentlyContinue) { throw 'Service already exists. Run this installation smoke on a fresh test host.' }
    if (Test-Path -LiteralPath (Join-Path $env:ProgramData 'ReliableSchedulerAgent')) { throw 'Existing service data found. Use a fresh disposable installation for the crash test.' }
    & (Join-Path $Package 'scripts/install.ps1') -LocalOnly
    $ping=Wait-Ready
    if($ping.reportStatus -ne 'local only'){throw 'Expected local-only service mode'}
    $before=Get-CimInstance Win32_Service -Filter "Name='ReliableSchedulerAgent'"
    $jobId=[guid]::NewGuid().ToString()
    $job=@{
        id=$jobId; name='Windows service smoke test'; enabled=$false
        schedule=@{'$type'='once';atUtc=[DateTimeOffset]::UtcNow.AddDays(1).ToString('o')}
        exePath=Join-Path $env:SystemRoot 'System32\cmd.exe'; arguments='/D /C echo service-ipc-ok'
        workingDirectory=Join-Path $env:SystemRoot 'System32'; timeoutSeconds=15
        retryAttempts=0; retryDelaySeconds=0; catchUp=0; interruptedRun=0
    }
    $saved=Send-Request 'save-job' $job
    if($saved.id -ne $jobId){throw 'Service job ID did not round-trip'}
    $queued=Send-Request 'run-now' @{jobId=$jobId}
    $deadline=[DateTime]::UtcNow.AddSeconds(30)
    do {
        $run=@(Send-Request 'get-runs' @{jobId=$jobId;limit=20}) | Where-Object id -eq $queued.runId
        if($run.status -eq 1){break}
        Start-Sleep -Milliseconds 300
    } while([DateTime]::UtcNow -lt $deadline)
    if($run.status -ne 1 -or $run.exitCode -ne 0){throw "Service command failed: $($run.status), exit $($run.exitCode)"}
    $attempt=@(Send-Request 'get-attempts' @{runId=$queued.runId})[0]
    if($attempt.stdout -notmatch 'service-ipc-ok'){throw 'Service output missing'}
    Write-Host 'PASS: installed Windows service, administrator pipe, LocalService process execution and captured output.'
    Restart-Service ReliableSchedulerAgent -ErrorAction Stop
    $null=Wait-Ready
    $history=@(Send-Request 'get-runs' @{jobId=$jobId;limit=20})|Where-Object id -eq $queued.runId
    if($history.status -ne 1){throw 'Service restart lost run history'}
    Write-Host 'PASS: graceful SCM restart preserves job and run journal.'
    $active=@(Send-Request 'list-jobs')|Where-Object runningNow
    if($active.Count -gt 0){throw 'Unexpected active jobs, refusing crash test'}
    $before=Get-CimInstance Win32_Service -Filter "Name='ReliableSchedulerAgent'"
    $serviceProcess=Get-Process -Id $before.ProcessId
    $expected=Join-Path $env:ProgramData 'ReliableSchedulerAgent\reliable-scheduler-agent.exe'
    if($serviceProcess.Path -ne $expected){throw 'SCM process executable did not match installed Rust worker'}
    $oldPid=$before.ProcessId
    Stop-Process -Id $oldPid -Force -ErrorAction Stop
    $deadline=[DateTime]::UtcNow.AddSeconds(55)
    do {
        Start-Sleep -Milliseconds 500
        $current=Get-CimInstance Win32_Service -Filter "Name='ReliableSchedulerAgent'"
        if($current.State -eq 'Running' -and $current.ProcessId -ne $oldPid -and $current.ProcessId -gt 0){break}
    } while([DateTime]::UtcNow -lt $deadline)
    if($current.State -ne 'Running' -or $current.ProcessId -eq $oldPid -or $current.ProcessId -eq 0){throw 'SCM did not recover the crashed service'}
    $null=Wait-Ready
    $history=@(Send-Request 'get-runs' @{jobId=$jobId;limit=20})|Where-Object id -eq $queued.runId
    if($history.status -ne 1){throw 'SCM crash recovery lost history'}
    Write-Host "PASS: actual SCM crash restart, PID $oldPid -> $($current.ProcessId), durable history intact."
    $settings=Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\ReliableSchedulerAgent'
    if($current.StartMode -ne 'Auto' -or $settings.DelayedAutoStart -ne 1 -or $current.StartName -ne 'NT AUTHORITY\LocalService'){throw 'Unexpected installed service startup configuration'}
    Write-Host 'PASS: service configured delayed automatic startup and LocalService account.'
    Start-Process -FilePath (Join-Path $env:ProgramData 'ReliableSchedulerAgent\ReliableScheduler.Tray.exe')
    Write-Host 'PASS: opened installed WinForms desktop client. Service remains running. Smoke job remains disabled for inspection.'
    Write-Host 'SERVICE_SMOKE_SUCCESS'
} catch {
    Write-Host "SERVICE_SMOKE_FAILED: $($_.Exception.Message)"
    exit 1
} finally { Stop-Transcript | Out-Null }
