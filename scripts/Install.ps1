<#
.SYNOPSIS
    PcAccessControl Windows 11 servisini, TrayApp'i, ACL/Watchdog korumasını ve BrowserUser izolasyonunu kurar.
#>
[CmdletBinding()]
param(
    [string]$ServerUrl = "http://156.233.71.74:5858",
    [string]$ApiKey = "CHANGE_ME_STRONG_DEVICE_API_KEY_64_CHARS",
    [string]$PcId = "ev-oyun-pc",
    [string]$AgentSecret = "CHANGE_ME_AGENT_BOOTSTRAP_SECRET_12345",
    [string]$MainUser = "MainUser",
    [string]$BrowserUser = "BrowserUser",
    [string]$InstallDir = "C:\Program Files\PcAccessControl",
    [string]$DataDir = "C:\ProgramData\PcAccessControl",
    [switch]$KioskShell
)

$ErrorActionPreference = "Stop"

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu kurulum scripti Yönetici (Administrator) yetkisiyle çalıştırılmalıdır."
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$serviceOut = Join-Path $InstallDir "Service"
$trayOut = Join-Path $InstallDir "TrayApp"

Write-Host "=== [1/5] Windows.Service & Windows.TrayApp derleniyor ===" -ForegroundColor Cyan
if (Get-Service -Name "PcAccessControlService" -ErrorAction SilentlyContinue) {
    Stop-Service -Name "PcAccessControlService" -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
}
Get-Process -Name "PcAccessControl.TrayApp" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
dotnet publish (Join-Path $repoRoot "src\Windows.Service\Windows.Service.csproj") -c Release -r win-x64 --self-contained false -o $serviceOut
dotnet publish (Join-Path $repoRoot "src\Windows.TrayApp\Windows.TrayApp.csproj") -c Release -r win-x64 --self-contained false -o $trayOut

New-Item -Path $DataDir -ItemType Directory -Force | Out-Null

Write-Host "=== [2/5] Servis yapılandırması yazılıyor ===" -ForegroundColor Cyan
$hubUrl = "$($ServerUrl.TrimEnd('/'))/hubs/control"
$trayExe = Join-Path $trayOut "PcAccessControl.TrayApp.exe"
$svcExe = Join-Path $serviceOut "PcAccessControl.WindowsService.exe"

$config = @{
    PcAccessService = @{
        ServerUrl = $ServerUrl
        HubUrl = $hubUrl
        ApiKey = $ApiKey
        PcId = $PcId
        AgentSecret = $AgentSecret
        MainUserName = $MainUser
        BrowserUserName = $BrowserUser
        DataDirectory = $DataDir
        TrayAppExePath = $trayExe
        ShutdownGraceSeconds = 60
        TimeZoneId = "Turkey Standard Time"
    }
}
$config | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $serviceOut "appsettings.json") -Encoding UTF8

Write-Host "=== [3/5] BrowserUser ve Chrome-only izolasyonu uygulanıyor ===" -ForegroundColor Cyan
& (Join-Path $PSScriptRoot "CreateBrowserUser.ps1") -UserName $BrowserUser
& (Join-Path $PSScriptRoot "LockdownChromeOnly.ps1") -UserName $BrowserUser -KioskShell:$KioskShell

Write-Host "=== [4/5] ACL, Windows Servisi ve Watchdog kuruluyor ===" -ForegroundColor Cyan
icacls $InstallDir /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-32-545:(OI)(CI)RX" | Out-Null
icacls $DataDir /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" | Out-Null

$svcName = "PcAccessControlService"
if (Get-Service -Name $svcName -ErrorAction SilentlyContinue) {
    sc.exe stop $svcName | Out-Null
    Start-Sleep -Seconds 2
    sc.exe delete $svcName | Out-Null
    Start-Sleep -Seconds 1
}

sc.exe create $svcName binPath= "`"$svcExe`"" start= auto obj= LocalSystem DisplayName= "PC Erişim Kontrol Servisi" | Out-Null
sc.exe description $svcName "Ebeveyn / Kardeş uzaktan oturum ve süre kontrol servisi" | Out-Null
sc.exe failure $svcName reset= 86400 actions= restart/3000/restart/5000/restart/10000 | Out-Null
sc.exe failureflag $svcName 1 | Out-Null
sc.exe sdset $svcName "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)" | Out-Null

$watchdogAction = New-ScheduledTaskAction -Execute "powershell.exe" -Argument "-NoProfile -WindowStyle Hidden -Command `"if ((Get-Service -Name '$svcName').Status -ne 'Running') { Start-Service -Name '$svcName' }`""
$triggerBoot = New-ScheduledTaskTrigger -AtStartup
$triggerRep = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 1)
$principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
Register-ScheduledTask -TaskName "PcAccessControlWatchdog" -Action $watchdogAction -Trigger @($triggerBoot, $triggerRep) -Principal $principal -Force | Out-Null

Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run" -Name "PcAccessControlTray" -Value "`"$trayExe`""

Write-Host "=== [5/5] Servis başlatılıyor ===" -ForegroundColor Cyan
Start-Service -Name $svcName
Start-Sleep -Seconds 1
if (-not (Get-Process -Name "PcAccessControl.TrayApp" -ErrorAction SilentlyContinue) -and (Test-Path $trayExe)) {
    Start-Process -FilePath $trayExe
}
Write-Host "[TAMAMLANDI] Kurulum başarıyla bitti." -ForegroundColor Green
