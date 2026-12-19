#Requires -RunAsAdministrator
param(
    [string]$Url = 'http://localhost:3000',
    [string]$BinaryPath,
    [switch]$ReplaceKey,
    [switch]$LocalOnly,
    [switch]$ServiceOnly
)

$ErrorActionPreference = 'Stop'
$serviceName = 'ReliableSchedulerAgent'
$root = Join-Path $env:ProgramData 'ReliableSchedulerAgent'
$exe = Join-Path $root 'reliable-scheduler-agent.exe'
$uiExe = Join-Path $root 'ReliableScheduler.Tray.exe'
$configPath = Join-Path $root 'agent.json'
$stateDir = Join-Path $root 'state'
$logsDir = Join-Path $root 'logs'
$imagePath = '"{0}" --service --config "{1}"' -f $exe, $configPath
if ((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion').InstallationType -eq 'Server Core') { $ServiceOnly = $true }

function Invoke-ServiceConfig {
    param([Parameter(Mandatory)][string[]]$Arguments)
    & sc.exe @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Service configuration failed (sc.exe exit $LASTEXITCODE)." }
}

function Assert-NoReparsePoint([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        $item = Get-Item -LiteralPath $Path -Force
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing to install through a reparse point: $Path"
        }
    }
}

function Set-PrivateAcl([string]$Path, [Security.Principal.SecurityIdentifier]$ServiceSid, [switch]$Writable) {
    $directory = (Get-Item -LiteralPath $Path -Force).PSIsContainer
    $acl = if ($directory) { [Security.AccessControl.DirectorySecurity]::new() } else { [Security.AccessControl.FileSecurity]::new() }
    $acl.SetAccessRuleProtection($true, $false)
    $admins = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-544')
    $system = [Security.Principal.SecurityIdentifier]::new('S-1-5-18')
    $acl.SetOwner($admins)
    $inherit = if ($directory) { [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit' } else { [Security.AccessControl.InheritanceFlags]::None }
    foreach ($sid in @($admins, $system)) {
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid, 'FullControl', $inherit, 'None', 'Allow'))
    }
    if ($ServiceSid) {
        $rights = if ($Writable) { 'Modify' } else { 'ReadAndExecute' }
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($ServiceSid, $rights, $inherit, 'None', 'Allow'))
    }
    Set-Acl -LiteralPath $Path -AclObject $acl
}

if (-not $BinaryPath) {
    $packaged = Join-Path (Split-Path $PSScriptRoot -Parent) 'reliable-scheduler-agent.exe'
    $BinaryPath = if (Test-Path -LiteralPath $packaged) { $packaged } else { & (Join-Path $PSScriptRoot 'build.ps1') -IncludeUI:(-not $ServiceOnly) }
}
$BinaryPath = (Resolve-Path -LiteralPath $BinaryPath).Path
$uiBinary = Join-Path (Split-Path $BinaryPath -Parent) 'ReliableScheduler.Tray.exe'
if (-not $ServiceOnly -and -not (Test-Path -LiteralPath $uiBinary)) { throw 'The C# desktop client is missing. Build with -IncludeUI or use -ServiceOnly.' }

$existing = Get-CimInstance Win32_Service -Filter "Name='$serviceName'"
if ($existing -and $existing.PathName -ne $imagePath) {
    throw "Existing service $serviceName has a different binary configuration. Inspect it before reinstalling."
}
foreach ($path in @($root, $exe, $uiExe, $configPath, $stateDir, $logsDir)) { Assert-NoReparsePoint $path }
if ((Test-Path -LiteralPath $root) -and -not $existing) {
    $owner = (Get-Acl -LiteralPath $root).GetOwner([Security.Principal.SecurityIdentifier]).Value
    if ($owner -notin @('S-1-5-32-544', 'S-1-5-18')) {
        throw "Existing installation directory has an unexpected owner: $root"
    }
}

$prior = if (Test-Path -LiteralPath $configPath) { Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json } else { $null }
if ($prior -and $prior.localOnly -and -not $PSBoundParameters.ContainsKey('Url') -and -not $ReplaceKey -and -not $env:CADENCE_AGENT_KEY) { $LocalOnly = $true }
if (-not $LocalOnly) {
if ($prior -and $prior.url -and -not $PSBoundParameters.ContainsKey('Url')) { $Url = $prior.url }
$key = if ($env:CADENCE_AGENT_KEY) { $env:CADENCE_AGENT_KEY } elseif ($prior -and $prior.key -and -not $ReplaceKey) { $prior.key } else {
    $secret = Read-Host 'Paste the workspace Agent execution API key' -AsSecureString
    [Net.NetworkCredential]::new('', $secret).Password
}
$parsedUrl = $null
if (-not [Uri]::TryCreate($Url, [UriKind]::Absolute, [ref]$parsedUrl) -or
    $parsedUrl.Scheme -notin @('http','https') -or $parsedUrl.UserInfo -or $parsedUrl.Query -or $parsedUrl.Fragment) {
    throw 'Enter a valid HTTP(S) base URL without credentials, query or fragment.'
}
$Url = $parsedUrl.AbsoluteUri.TrimEnd('/')
if ($key) { $key = $key.Trim() }
if (-not $key -or -not $key.StartsWith('cd_live_')) { throw 'An Agent execution key is required.' }

# Validate credentials while the control plane is reachable. A network outage
# must not prevent configuring a service that will reconnect later.
try {
    $identity = Invoke-RestMethod -Method Get -Uri "$Url/api/agent/status" -Headers @{ 'x-api-key' = $key } -TimeoutSec 10
    if ($identity.scope -ne 'agent:execute') { throw 'Unexpected agent status response.' }
    Write-Host "Verified agent key for workspace $($identity.workspaceId)."
}
catch {
    $response = $_.Exception.Response
    if ($response -and [int]$response.StatusCode -in @(401,403)) { throw 'Agent key rejected by the control plane.' }
    Write-Warning 'The control plane could not verify the key now. The service will attempt to connect when it starts.'
}
}

if (-not (Test-Path -LiteralPath $root)) {
    New-Item -ItemType Directory -Path $root | Out-Null
    Set-PrivateAcl $root
}

if ($existing) {
    $registered = Get-Service -Name $serviceName -ErrorAction Stop
    if ($registered.Status -ne 'Stopped') {
        Stop-Service -Name $serviceName -ErrorAction Stop
        $registered.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(50))
    }
} else {
    New-Service -Name $serviceName -BinaryPathName $imagePath -DisplayName 'Reliable Scheduler Agent' -StartupType Automatic | Out-Null
}

# LocalService has a limited account context; the service SID grants the
# specific service access to its private configuration and state.
Invoke-ServiceConfig @('config', $serviceName, 'obj=', 'NT AUTHORITY\LocalService', 'start=', 'delayed-auto')
Invoke-ServiceConfig @('sidtype', $serviceName, 'unrestricted')
Invoke-ServiceConfig @('description', $serviceName, 'Reliable Scheduler: durable local jobs and optional Cadence remote execution.')
Invoke-ServiceConfig @('failure', $serviceName, 'reset=', '86400', 'actions=', 'restart/10000/restart/30000/restart/60000')
Invoke-ServiceConfig @('failureflag', $serviceName, '1')

$serviceSid = [Security.Principal.NTAccount]::new("NT SERVICE\$serviceName").Translate([Security.Principal.SecurityIdentifier])
Set-PrivateAcl $root $serviceSid
foreach ($directory in @($stateDir, $logsDir)) {
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    Set-PrivateAcl $directory $serviceSid -Writable
}

$stagedConfig = Join-Path $root ("agent-" + [guid]::NewGuid().ToString('N') + '.tmp')
try {
    $json = if ($LocalOnly) { @{ localOnly = $true } | ConvertTo-Json -Compress } else { @{ url = $Url; key = $key; localOnly = $false } | ConvertTo-Json -Compress }
    [IO.File]::WriteAllText($stagedConfig, $json)
    Set-PrivateAcl $stagedConfig $serviceSid
    & $BinaryPath --check-config --config $stagedConfig
    if ($LASTEXITCODE -ne 0) { throw 'Agent configuration validation failed.' }
    if ($BinaryPath -ne $exe) { Copy-Item -LiteralPath $BinaryPath -Destination $exe -Force }
    Set-PrivateAcl $exe $serviceSid
    if (-not $ServiceOnly) {
        if ($uiBinary -ne $uiExe) { Copy-Item -LiteralPath $uiBinary -Destination $uiExe -Force }
        Set-PrivateAcl $uiExe $serviceSid
    }
    Move-Item -LiteralPath $stagedConfig -Destination $configPath -Force
    Set-PrivateAcl $configPath $serviceSid
}
finally {
    if (Test-Path -LiteralPath $stagedConfig) { Remove-Item -LiteralPath $stagedConfig -Force }
}

Start-Service -Name $serviceName
$registered = Get-Service -Name $serviceName
$registered.WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
$registered.Refresh()
$actual = Get-CimInstance Win32_Service -Filter "Name='$serviceName'"
$delayed = (Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Services\$serviceName" -Name DelayedAutoStart).DelayedAutoStart
if ($registered.Status -ne 'Running' -or $actual.StartMode -ne 'Auto' -or $delayed -ne 1 -or
    $actual.PathName -ne $imagePath -or $actual.StartName -ne 'NT AUTHORITY\LocalService') {
    throw 'Agent service registration verification failed.'
}
Invoke-ServiceConfig @('qfailure', $serviceName)
Write-Host 'Verified: agent service is running, delayed automatic startup is enabled, and crash recovery is configured.'
Write-Host "Configuration: $configPath"
Write-Host "Diagnostics: $logsDir\agent.log"
if (-not $ServiceOnly) {
    $shortcutPath = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Reliable Scheduler Client.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = (Get-Command powershell.exe).Source
    $shortcut.Arguments = '-NoProfile -WindowStyle Hidden -Command "Start-Process -Verb RunAs -FilePath ''' + $uiExe.Replace("'", "''") + '''"'
    $shortcut.WorkingDirectory = $env:ProgramData
    $shortcut.Save()
    Write-Host 'Open Reliable Scheduler Client from the Start menu to manage local jobs.'
}
