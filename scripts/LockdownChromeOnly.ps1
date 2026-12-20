<#
.SYNOPSIS
    BrowserUser hesabını yalnızca Google Chrome çalışacak şekilde izole eder (AppLocker + Registry RestrictRun + Opsiyonel Kiosk Shell).
#>
[CmdletBinding()]
param(
    [string]$UserName = "BrowserUser",
    [switch]$KioskShell
)

$ErrorActionPreference = "Stop"

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu script Yönetici (Administrator) yetkisiyle çalıştırılmalıdır."
}

$sid = (New-Object System.Security.Principal.NTAccount($UserName)).Translate([System.Security.Principal.SecurityIdentifier]).Value
Write-Host "[INFO] Hedef Kullanıcı: $UserName ($sid)" -ForegroundColor Cyan

# 1. AppLocker XML politikası
$xmlContent = @"
<?xml version="1.0" encoding="utf-8"?>
<AppLockerPolicy Version="1">
  <RuleCollection Type="Exe" EnforcementMode="Enabled">
    <FilePathRule Id="fd686d83-a829-4351-8ff4-27c7de5755d2" Name="Allow Chrome for BrowserUser" Description="Chrome allowed" UserOrGroupSid="$sid" Action="Allow">
      <Conditions><FilePathCondition Path="%PROGRAMFILES%\Google\Chrome\Application\*" /></Conditions>
    </FilePathRule>
    <FilePathRule Id="11111111-a829-4351-8ff4-27c7de5755d3" Name="Allow Chrome x86 for BrowserUser" Description="Chrome x86 allowed" UserOrGroupSid="$sid" Action="Allow">
      <Conditions><FilePathCondition Path="C:\Program Files (x86)\Google\Chrome\Application\*" /></Conditions>
    </FilePathRule>
    <FilePathRule Id="9c222222-a829-4351-8ff4-27c7de5755d4" Name="Allow Windows Core for BrowserUser" Description="Core Windows binaries" UserOrGroupSid="$sid" Action="Allow">
      <Conditions><FilePathCondition Path="%WINDIR%\*" /></Conditions>
    </FilePathRule>
    <FilePathRule Id="33333333-a829-4351-8ff4-27c7de5755d5" Name="Allow Administrators" Description="Unrestricted admins" UserOrGroupSid="S-1-5-32-544" Action="Allow">
      <Conditions><FilePathCondition Path="*" /></Conditions>
    </FilePathRule>
    <FilePathRule Id="44444444-a829-4351-8ff4-27c7de5755d6" Name="Allow Other Authenticated Users" Description="Keep MainUser unrestricted" UserOrGroupSid="S-1-5-11" Action="Allow">
      <Conditions><FilePathCondition Path="*" /></Conditions>
    </FilePathRule>
    <FilePathRule Id="55555555-a829-4351-8ff4-27c7de5755d7" Name="Deny ProgramFiles except Chrome for BrowserUser" Description="Block other apps" UserOrGroupSid="$sid" Action="Deny">
      <Conditions><FilePathCondition Path="%PROGRAMFILES%\*" /></Conditions>
      <Exceptions><FilePathCondition Path="%PROGRAMFILES%\Google\Chrome\Application\*" /></Exceptions>
    </FilePathRule>
    <FilePathRule Id="66666666-a829-4351-8ff4-27c7de5755d8" Name="Deny User Profile Apps for BrowserUser" Description="Block portable games/apps" UserOrGroupSid="$sid" Action="Deny">
      <Conditions><FilePathCondition Path="C:\Users\*" /></Conditions>
    </FilePathRule>
  </RuleCollection>
  <RuleCollection Type="Script" EnforcementMode="Enabled">
    <FilePathRule Id="77777777-a829-4351-8ff4-27c7de5755d9" Name="Allow Scripts for Admins" Description="" UserOrGroupSid="S-1-5-32-544" Action="Allow">
      <Conditions><FilePathCondition Path="*" /></Conditions>
    </FilePathRule>
    <FilePathRule Id="88888888-a829-4351-8ff4-27c7de5755da" Name="Deny Scripts for BrowserUser" Description="Block .ps1/.bat/.cmd" UserOrGroupSid="$sid" Action="Deny">
      <Conditions><FilePathCondition Path="*" /></Conditions>
    </FilePathRule>
  </RuleCollection>
  <RuleCollection Type="Msi" EnforcementMode="Enabled">
    <FilePathRule Id="99999999-a829-4351-8ff4-27c7de5755db" Name="Allow MSI for Admins" Description="" UserOrGroupSid="S-1-5-32-544" Action="Allow">
      <Conditions><FilePathCondition Path="*" /></Conditions>
    </FilePathRule>
    <FilePathRule Id="aaaaaaaa-a829-4351-8ff4-27c7de5755dc" Name="Deny MSI for BrowserUser" Description="" UserOrGroupSid="$sid" Action="Deny">
      <Conditions><FilePathCondition Path="*" /></Conditions>
    </FilePathRule>
  </RuleCollection>
  <RuleCollection Type="Appx" EnforcementMode="Enabled">
    <FilePublisherRule Id="bbbbbbbb-a829-4351-8ff4-27c7de5755dd" Name="Allow Store Apps for Admins" Description="" UserOrGroupSid="S-1-5-32-544" Action="Allow">
      <Conditions><FilePublisherCondition PublisherName="*" PackageName="*" BinaryName="*"><BinaryVersionRange LowSection="0.0.0.0" HighSection="*" /></FilePublisherCondition></Conditions>
    </FilePublisherRule>
    <FilePublisherRule Id="cccccccc-a829-4351-8ff4-27c7de5755de" Name="Deny Store Apps for BrowserUser" Description="" UserOrGroupSid="$sid" Action="Deny">
      <Conditions><FilePublisherCondition PublisherName="*" PackageName="*" BinaryName="*"><BinaryVersionRange LowSection="0.0.0.0" HighSection="*" /></FilePublisherCondition></Conditions>
    </FilePublisherRule>
  </RuleCollection>
</AppLockerPolicy>
"@

$tmpXml = Join-Path $env:TEMP "PcAccess_AppLocker.xml"
Set-Content -Path $tmpXml -Value $xmlContent -Encoding UTF8

try {
    sc.exe config AppIDSvc start= auto | Out-Null
    Start-Service AppIDSvc -ErrorAction SilentlyContinue
    Set-AppLockerPolicy -XmlPolicy $tmpXml
    Write-Host "[OK] AppLocker kuralları uygulandı." -ForegroundColor Green
} catch {
    Write-Warning "AppLocker uygulanamadı (Windows Home sürümünde AppLocker kısıtlı olabilir): $($_.Exception.Message)"
} finally {
    Remove-Item $tmpXml -Force -ErrorAction SilentlyContinue
}

# 2. Registry RestrictRun & Kısıtlamalar (Tüm Windows 11 sürümlerinde çalışır)
$hivePath = "C:\Users\$UserName\NTUSER.DAT"
$regRoot = "Registry::HKEY_USERS\$sid"
$loaded = $false

if (-not (Test-Path $regRoot)) {
    if (Test-Path $hivePath) {
        reg load "HKU\$sid" "$hivePath" | Out-Null
        $loaded = $true
    }
}

if (Test-Path $regRoot) {
    $explorerPol = "$regRoot\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer"
    $restrictRun = "$explorerPol\RestrictRun"
    $sysPol = "$regRoot\Software\Microsoft\Windows\CurrentVersion\Policies\System"
    $cmdPol = "$regRoot\Software\Policies\Microsoft\Windows\System"

    New-Item -Path $explorerPol -Force | Out-Null
    New-Item -Path $restrictRun -Force | Out-Null
    New-Item -Path $sysPol -Force | Out-Null
    New-Item -Path $cmdPol -Force | Out-Null

    Set-ItemProperty -Path $explorerPol -Name "RestrictRun" -Value 1 -Type DWord
    Set-ItemProperty -Path $explorerPol -Name "NoRun" -Value 1 -Type DWord
    Set-ItemProperty -Path $explorerPol -Name "NoControlPanel" -Value 1 -Type DWord

    Set-ItemProperty -Path $restrictRun -Name "1" -Value "chrome.exe" -Type String
    Set-ItemProperty -Path $restrictRun -Name "2" -Value "PcAccessControl.TrayApp.exe" -Type String

    Set-ItemProperty -Path $cmdPol -Name "DisableCMD" -Value 2 -Type DWord
    Set-ItemProperty -Path $sysPol -Name "DisableTaskMgr" -Value 1 -Type DWord
    Set-ItemProperty -Path $sysPol -Name "DisableRegistryTools" -Value 1 -Type DWord

    if ($KioskShell) {
        $chrome = "C:\Program Files\Google\Chrome\Application\chrome.exe"
        if (-not (Test-Path $chrome)) { $chrome = "C:\Program Files (x86)\Google\Chrome\Application\chrome.exe" }
        $winlogon = "$regRoot\Software\Microsoft\Windows NT\CurrentVersion\Winlogon"
        New-Item -Path $winlogon -Force | Out-Null
        Set-ItemProperty -Path $winlogon -Name "Shell" -Value $chrome -Type String
        Write-Host "[OK] BrowserUser için Kiosk Shell ($chrome) ayarlandı." -ForegroundColor Green
    }

    if ($loaded) {
        [gc]::Collect()
        [gc]::WaitForPendingFinalizers()
        reg unload "HKU\$sid" | Out-Null
    }
    Write-Host "[OK] Registry Chrome-only izolasyonu uygulandı." -ForegroundColor Green
} else {
    Write-Warning "BrowserUser profili (NTUSER.DAT) henüz oluşturulmamış. Kullanıcı ilk kez oturum açtıktan sonra bu scripti tekrar çalıştırın."
}
