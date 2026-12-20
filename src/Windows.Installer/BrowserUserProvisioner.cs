using System.Security.Principal;

namespace PcAccessControl.Installer;

public static class BrowserUserProvisioner
{
    public static string EnsureBrowserUser(string userName)
    {
        var script = $@"
$ErrorActionPreference = 'Stop'
$user = '{userName}'
$existing = Get-LocalUser -Name $user -ErrorAction SilentlyContinue
if (-not $existing) {{
    New-LocalUser -Name $user -FullName 'Tarayıcı Kullanıcısı' -Description 'Sadece Google Chrome izole hesabı' -NoPassword -UserMayNotChangePassword | Out-Null
    Write-Host ""Created local user $user""
}} else {{
    Write-Host ""Local user $user already exists""
}}

# Passwordless direct logon (PasswordRequired=No, explicit empty password, never expires)
net user $user """" /passwordreq:no /logonpasswordchg:no | Out-Null
Set-LocalUser -Name $user -Password ([SecureString]::new()) -PasswordNeverExpires $true -UserMayChangePassword $false

$usersGroup = ([System.Security.Principal.SecurityIdentifier]'S-1-5-32-545').Translate([System.Security.Principal.NTAccount]).Value.Split('\')[-1]
$inGroup = Get-LocalGroupMember -Group $usersGroup -ErrorAction SilentlyContinue | Where-Object {{ $_.Name -like ""*\$user"" }}
if (-not $inGroup) {{
    Add-LocalGroupMember -Group $usersGroup -Member $user
}}

# Ensure profile directory exists or create Chrome shortcut in Public/Desktop fallback if profile not yet initialized
$chromePath = 'C:\Program Files\Google\Chrome\Application\chrome.exe'
if (-not (Test-Path $chromePath)) {{
    $chromePath = 'C:\Program Files (x86)\Google\Chrome\Application\chrome.exe'
}}

$profileDesktop = ""C:\Users\$user\Desktop""
if (Test-Path $profileDesktop) {{
    $wsh = New-Object -ComObject WScript.Shell
    $sc = $wsh.CreateShortcut(""$profileDesktop\Google Chrome.lnk"")
    $sc.TargetPath = $chromePath
    $sc.Save()
}}

$sid = (New-Object System.Security.Principal.NTAccount($user)).Translate([System.Security.Principal.SecurityIdentifier]).Value
Write-Output ""SID:$sid""
";
        var (exit, stdout, stderr) = CommandRunner.RunPowerShell(script);
        if (exit != 0)
        {
            throw new InvalidOperationException($"BrowserUser oluşturulamadı: {stderr}\n{stdout}");
        }

        var sidLine = stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(l => l.StartsWith("SID:", StringComparison.Ordinal));
        return sidLine?[4..].Trim()
               ?? new NTAccount(userName).Translate(typeof(SecurityIdentifier)).Value;
    }
}
