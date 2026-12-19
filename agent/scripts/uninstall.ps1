#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'
$name = 'ReliableSchedulerAgent'
$service = Get-Service -Name $name -ErrorAction SilentlyContinue
if ($service) {
    if ($service.Status -ne 'Stopped') {
        Stop-Service -Name $name
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(50))
    }
    sc.exe delete $name
    if ($LASTEXITCODE -ne 0) { throw 'Could not remove agent service registration.' }
}
$shortcutPath = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Reliable Scheduler Client.lnk'
if (Test-Path -LiteralPath $shortcutPath) { Remove-Item -LiteralPath $shortcutPath -Force }
Write-Host 'Agent service unregistered. Configuration, executable, pending results and diagnostics remain in ProgramData.'
Write-Host 'Revoke the workspace agent key if retiring this host.'
