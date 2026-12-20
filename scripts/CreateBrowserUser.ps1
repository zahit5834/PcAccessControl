<#
.SYNOPSIS
    Yalnızca Google Chrome kullanacak standart Windows hesabı (BrowserUser) oluşturur.
#>
[CmdletBinding()]
param(
    [string]$UserName = "BrowserUser",
    [string]$FullName = "Tarayıcı Kullanıcısı"
)

$ErrorActionPreference = "Stop"

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu script Yönetici (Administrator) yetkisiyle çalıştırılmalıdır."
}

$existing = Get-LocalUser -Name $UserName -ErrorAction SilentlyContinue
if (-not $existing) {
    New-LocalUser -Name $UserName `
        -FullName $FullName `
        -Description "Sadece Google Chrome izole hesabı" `
        -NoPassword `
        -UserMayNotChangePassword | Out-Null
    Write-Host "[OK] Yerel kullanıcı '$UserName' oluşturuldu." -ForegroundColor Green
} else {
    Write-Host "[INFO] Yerel kullanıcı '$UserName' zaten mevcut." -ForegroundColor Yellow
}

# Şifresiz doğrudan giriş (PasswordRequired=No, boş parola, süresi dolmaz)
net user $UserName "" /passwordreq:no /logonpasswordchg:no | Out-Null
Set-LocalUser -Name $UserName -Password ([SecureString]::new()) -PasswordNeverExpires $true -UserMayChangePassword $false
Write-Host "[OK] '$UserName' hesabı şifresiz giriş için yapılandırıldı." -ForegroundColor Green

$usersGroupName = ([System.Security.Principal.SecurityIdentifier]"S-1-5-32-545").Translate([System.Security.Principal.NTAccount]).Value.Split("\")[-1]
$isMember = Get-LocalGroupMember -Group $usersGroupName -ErrorAction SilentlyContinue | Where-Object { $_.Name -like "*\$UserName" }
if (-not $isMember) {
    Add-LocalGroupMember -Group $usersGroupName -Member $UserName
    Write-Host "[OK] '$UserName' yerel '$usersGroupName' grubuna eklendi." -ForegroundColor Green
}

$chromeExe = "C:\Program Files\Google\Chrome\Application\chrome.exe"
if (-not (Test-Path $chromeExe)) {
    $chromeExe = "C:\Program Files (x86)\Google\Chrome\Application\chrome.exe"
}

$desktopPath = "C:\Users\$UserName\Desktop"
if ((Test-Path $desktopPath) -and (Test-Path $chromeExe)) {
    $wsh = New-Object -ComObject WScript.Shell
    $shortcut = $wsh.CreateShortcut("$desktopPath\Google Chrome.lnk")
    $shortcut.TargetPath = $chromeExe
    $shortcut.Save()
    Write-Host "[OK] Masaüstüne Chrome kısayolu eklendi." -ForegroundColor Green
}

$sid = (New-Object System.Security.Principal.NTAccount($UserName)).Translate([System.Security.Principal.SecurityIdentifier]).Value
Write-Host "[SID] $UserName => $sid" -ForegroundColor Cyan
