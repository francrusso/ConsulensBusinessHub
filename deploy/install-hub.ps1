<#
  Consulens Business Hub: installation on the .21 (docs/DEPLOYMENT.md, D-156).
  Creates folders, IIS app pool and site (HTTP binding only: the HTTPS certificate is added afterwards with win-acme),
  the Worker Windows service, folder permissions and the environment variables of both.
  It does NOT start the Worker (the SQL logins and the Elsa tables come first) and does NOT touch other IIS sites.
  Secrets (Google client secret) are asked here and written only in the IIS configuration and in the service registry key.

  Run in PowerShell as administrator:
    powershell -ExecutionPolicy Bypass -File C:\ConsulensBusinessHubDeploy\install-hub.ps1
  Safe to run again: it updates what exists.
#>
param(
    [string]$Root = 'C:\ConsulensBusinessHubDeploy',
    [string]$HostName = 'hub.consulens.online',
    [string]$SqlServer = 'localhost',
    [string]$Database = 'ConsulensBusinessHub',
    [string]$Environment = 'Staging'
)

$ErrorActionPreference = 'Stop'
$pool = 'ConsulensHub'
$site = 'ConsulensHub'
$service = 'ConsulensHubWorker'

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Avviare PowerShell come amministratore.'
}
foreach ($p in "$Root\api\ConsulensHub.Api.exe", "$Root\worker\ConsulensHub.Worker.exe") {
    if (-not (Test-Path $p)) { throw "Manca $p : copiare le cartelle api e worker in $Root." }
}
if ((Get-WindowsFeature Web-WebSockets).InstallState -ne 'Installed') { throw 'Installare prima i WebSocket: Install-WindowsFeature Web-WebSockets' }

Write-Host "`nDati per l'accesso con Google (client OAuth del dominio aziendale)." -ForegroundColor Cyan
$googleClientId = Read-Host 'Client ID di Google'
$googleSecret = Read-Host 'Client secret di Google (non viene mostrato)' -AsSecureString
$domain = Read-Host 'Dominio Google Workspace aziendale (es. consulens.it)'
$bootstrap = Read-Host 'Email del primo Super Amministratore'
$secretPlain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($googleSecret))
if (-not $googleClientId -or -not $secretPlain -or -not $domain -or -not $bootstrap) { throw 'Tutti e quattro i dati sono obbligatori.' }

# 1. Folders
$attachments = "$Root\allegati"; $keys = "$Root\chiavi"; $logs = "$Root\api\logs"; $workerData = "$Root\worker-dati"
foreach ($d in $attachments, $keys, $logs, $workerData) { New-Item -ItemType Directory -Force -Path $d | Out-Null }

# 2. Shared configuration (no secret in files: environment variables only)
$connection = "Server=$SqlServer;Database=$Database;Integrated Security=True;Encrypt=True;TrustServerCertificate=True"
$common = [ordered]@{
    'ConnectionStrings__Hub'               = $connection
    'DataProtection__KeysPath'             = $keys
    'Modules__Support__AttachmentsPath'    = $attachments
    'Authentication__Google__ClientId'     = $googleClientId
    'Authentication__Google__ClientSecret' = $secretPlain
}
$apiVars = [ordered]@{ 'ASPNETCORE_ENVIRONMENT' = $Environment }
$common.GetEnumerator() | ForEach-Object { $apiVars[$_.Key] = $_.Value }
$apiVars['StaffAccess__AllowedDomains__0'] = $domain
$apiVars['StaffAccess__BootstrapSuperAdminEmail'] = $bootstrap
$workerVars = [ordered]@{ 'DOTNET_ENVIRONMENT' = $Environment; 'Worker__DataPath' = $workerData }
$common.GetEnumerator() | ForEach-Object { $workerVars[$_.Key] = $_.Value }

# 3. IIS app pool and site
Import-Module WebAdministration
if (-not (Test-Path "IIS:\AppPools\$pool")) { New-WebAppPool -Name $pool | Out-Null }
Set-ItemProperty "IIS:\AppPools\$pool" -Name managedRuntimeVersion -Value ''
Set-ItemProperty "IIS:\AppPools\$pool" -Name startMode -Value 'AlwaysRunning'
Set-ItemProperty "IIS:\AppPools\$pool" -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
# IIS configuration cmdlets, not appcmd: values (the client secret) may hold characters the command line would misread.
$envFilter = "system.applicationHost/applicationPools/add[@name='$pool']/environmentVariables"
foreach ($name in $apiVars.Keys) {
    $existing = Get-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter "$envFilter/add[@name='$name']" -Name 'name' -ErrorAction SilentlyContinue
    if ($existing) { Remove-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $envFilter -Name '.' -AtElement @{ name = $name } }
    Add-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $envFilter -Name '.' -Value @{ name = $name; value = $apiVars[$name] }
}
if (-not (Get-Website -Name $site)) {
    New-Website -Name $site -PhysicalPath "$Root\api" -ApplicationPool $pool -HostHeader $HostName -Port 80 | Out-Null
} else {
    Set-ItemProperty "IIS:\Sites\$site" -Name physicalPath -Value "$Root\api"
    Set-ItemProperty "IIS:\Sites\$site" -Name applicationPool -Value $pool
}

# 4. Worker service (virtual account NT SERVICE\ConsulensHubWorker), not started here
if (-not (Get-Service -Name $service -ErrorAction SilentlyContinue)) {
    & sc.exe create $service DisplayName= "ConsulensHub Worker" binPath= "`"$Root\worker\ConsulensHub.Worker.exe`"" start= delayed-auto obj= "NT SERVICE\$service" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Servizio Worker non creato.' }
    & sc.exe description $service 'Consulens Business Hub: lavori in background' | Out-Null
}
$envLines = $workerVars.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }
New-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$service" -Name Environment -PropertyType MultiString -Value ([string[]]$envLines) -Force | Out-Null

# 5. Folder permissions
$poolId = "IIS AppPool\$pool"; $workerId = "NT SERVICE\$service"
& icacls "$Root\api" /grant "${poolId}:(OI)(CI)RX" /T /Q | Out-Null
& icacls $logs /grant "${poolId}:(OI)(CI)M" /Q | Out-Null
& icacls "$Root\worker" /grant "${workerId}:(OI)(CI)RX" /T /Q | Out-Null
& icacls $workerData /inheritance:r /grant:r "Administrators:(OI)(CI)F" "SYSTEM:(OI)(CI)F" "${workerId}:(OI)(CI)M" /Q | Out-Null
foreach ($d in $attachments, $keys) {
    & icacls $d /inheritance:r /grant:r "Administrators:(OI)(CI)F" "SYSTEM:(OI)(CI)F" "${poolId}:(OI)(CI)M" "${workerId}:(OI)(CI)M" /Q | Out-Null
}
$secretPlain = $null

Write-Host "`nFatto." -ForegroundColor Green
Write-Host " - Sito IIS '$site' su http://$HostName (il certificato HTTPS si aggiunge con win-acme)"
Write-Host " - Servizio '$service' creato ma NON avviato"
Write-Host "Ora gli accessi SQL per '$poolId' e '$workerId' (DEPLOYMENT.md, passo 5.3), poi l'avvio del Worker."
