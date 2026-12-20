<#
.SYNOPSIS
    PcAccessControl servisini, Watchdog görevini, Registry kısıtlamalarını ve isteğe bağlı olarak BrowserUser hesabını kaldırır.
#>
[CmdletBinding()]
param(
    [string]$BrowserUser = "BrowserUser",
    [string]$InstallDir = "C:\Program Files\PcAccessControl",
    [switch]$DeleteBrowserUser
)

$ErrorActionPreference = "Continue"

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu script Yönetici (Administrator) yetkisiyle çalıştırılmalıdır."
}

$svcName = "PcAccessControlService"
if (Get-Service -Name $svcName -ErrorAction SilentlyContinue) {
    sc.exe sdset $svcName "D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPWPDTLOCRRC;;;SY)" | Out-Null
    sc.exe stop $svcName | Out-Null
    Start-Sleep -Seconds 2
    sc.exe delete $svcName | Out-Null
    Write-Host "[OK] Windows servisi kaldırıldı." -ForegroundColor Green
}

Unregister-ScheduledTask -TaskName "PcAccessControlWatchdog" -Confirm:$false -ErrorAction SilentlyContinue
Remove-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run" -Name "PcAccessControlTray" -ErrorAction SilentlyContinue
Get-Process -Name "PcAccessControl.TrayApp" -ErrorAction SilentlyContinue | Stop-Process -Force

# AppLocker temizliği
try {
    $emptyPolicy = '<AppLockerPolicy Version="1"><RuleCollection Type="Exe" EnforcementMode="NotConfigured" /></AppLockerPolicy>'
    $tmp = Join-Path $env:TEMP "PcAccess_ClearAppLocker.xml"
    Set-Content -Path $tmp -Value $emptyPolicy -Encoding UTF8
    Set-AppLockerPolicy -XmlPolicy $tmp
    Remove-Item $tmp -Force -ErrorAction SilentlyContinue
} catch {}

# BrowserUser registry temizliği
try {
    $sid = (New-Object System.Security.Principal.NTAccount($BrowserUser)).Translate([System.Security.Principal.SecurityIdentifier]).Value
    $hivePath = "C:\Users\$BrowserUser\NTUSER.DAT"
    $regRoot = "Registry::HKEY_USERS\$sid"
    $loaded = $false
    if (-not (Test-Path $regRoot) -and (Test-Path $hivePath)) {
        reg load "HKU\$sid" "$hivePath" | Out-Null
        $loaded = $true
    }
    if (Test-Path $regRoot) {
        Remove-ItemProperty -Path "$regRoot\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer" -Name "RestrictRun","NoRun","NoControlPanel" -ErrorAction SilentlyContinue
        Remove-Item -Path "$regRoot\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer\RestrictRun" -Recurse -ErrorAction SilentlyContinue
        Remove-ItemProperty -Path "$regRoot\Software\Policies\Microsoft\Windows\System" -Name "DisableCMD" -ErrorAction SilentlyContinue
        Remove-ItemProperty -Path "$regRoot\Software\Microsoft\Windows\CurrentVersion\Policies\System" -Name "DisableCMD","DisableTaskMgr","DisableRegistryTools" -ErrorAction SilentlyContinue
        Remove-ItemProperty -Path "$regRoot\Software\Microsoft\Windows NT\CurrentVersion\Winlogon" -Name "Shell" -ErrorAction SilentlyContinue
        if ($loaded) {
            [gc]::Collect()
            [gc]::WaitForPendingFinalizers()
            reg unload "HKU\$sid" | Out-Null
        }
    }
} catch {}

if ($DeleteBrowserUser) {
    Remove-LocalUser -Name $BrowserUser -ErrorAction SilentlyContinue
    Write-Host "[OK] '$BrowserUser' hesabı silindi." -ForegroundColor Green
}

if (Test-Path $InstallDir) {
    Remove-Item -Path $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "[TAMAMLANDI] Kaldırma işlemi bitti." -ForegroundColor Green
