# Removes ReliableScheduler: stops and deletes the service, removes the tray
# autostart entry. -PurgeData also deletes the journal, history and logs.
#Requires -RunAsAdministrator
param(
    [switch]$PurgeData
)

$null = sc.exe query ReliableScheduler
if ($LASTEXITCODE -eq 0) {
    Write-Host "Stopping service..."
    sc.exe stop ReliableScheduler | Out-Null
    Start-Sleep -Seconds 3
    Write-Host "Deleting service..."
    sc.exe delete ReliableScheduler | Out-Null
}

Remove-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" `
    -Name "ReliableSchedulerTray" -ErrorAction SilentlyContinue

if ($PurgeData) {
    Write-Host "Deleting data (journal, history, logs)..."
    Remove-Item "$env:ProgramData\ReliableScheduler" -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "Done. (Running job processes are not killed; they finish or time out on their own.)"
