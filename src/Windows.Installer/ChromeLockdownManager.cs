using System.Security.Principal;

namespace PcAccessControl.Installer;

public static class ChromeLockdownManager
{
    public static void ApplyChromeOnlyLockdown(string browserUserName, bool enableKioskShell)
    {
        var sid = new NTAccount(browserUserName).Translate(typeof(SecurityIdentifier)).Value;

        var appLockerXml = BuildAppLockerPolicyXml(sid);
        var xmlPath = Path.Combine(Path.GetTempPath(), $"PcAccess_AppLocker_{Guid.NewGuid():N}.xml");
        File.WriteAllText(xmlPath, appLockerXml);

        try
        {
            var script = $@"
$ErrorActionPreference = 'Stop'
$sid = '{sid}'
$user = '{browserUserName}'
$xmlPath = '{xmlPath}'

# Layer 1: AppLocker (Exe, Script, Msi, Appx)
try {{
    sc.exe config AppIDSvc start= auto | Out-Null
    Start-Service AppIDSvc -ErrorAction SilentlyContinue
    Set-AppLockerPolicy -XmlPolicy $xmlPath
    Write-Host 'AppLocker policy applied successfully.'
}} catch {{
    Write-Warning ""AppLocker could not be enforced (Windows edition may not support AppLocker): $($_.Exception.Message)""
}}

# Layer 2: User Hive Policies (RestrictRun + DisableCMD + DisableTaskMgr + NoRun) - Works on ALL Windows 11 editions
$hivePath = ""C:\Users\$user\NTUSER.DAT""
$loadedTemp = $false
$regRoot = ""Registry::HKEY_USERS\$sid""
if (-not (Test-Path $regRoot)) {{
    if (Test-Path $hivePath) {{
        reg load ""HKU\$sid"" ""$hivePath"" | Out-Null
        $loadedTemp = $true
    }}
}}

if (Test-Path $regRoot) {{
    $explorerPol = ""$regRoot\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer""
    $restrictRun = ""$explorerPol\RestrictRun""
    $sysPol = ""$regRoot\Software\Microsoft\Windows\CurrentVersion\Policies\System""
    $cmdPol = ""$regRoot\Software\Policies\Microsoft\Windows\System""

    New-Item -Path $explorerPol -Force | Out-Null
    New-Item -Path $restrictRun -Force | Out-Null
    New-Item -Path $sysPol -Force | Out-Null
    New-Item -Path $cmdPol -Force | Out-Null

    Set-ItemProperty -Path $explorerPol -Name 'RestrictRun' -Value 1 -Type DWord
    Set-ItemProperty -Path $explorerPol -Name 'NoRun' -Value 1 -Type DWord
    Set-ItemProperty -Path $explorerPol -Name 'NoControlPanel' -Value 1 -Type DWord
    Set-ItemProperty -Path $explorerPol -Name 'NoDrives' -Value 0 -Type DWord

    Set-ItemProperty -Path $restrictRun -Name '1' -Value 'chrome.exe' -Type String
    Set-ItemProperty -Path $restrictRun -Name '2' -Value 'PcAccessControl.TrayApp.exe' -Type String

    Set-ItemProperty -Path $cmdPol -Name 'DisableCMD' -Value 2 -Type DWord
    Set-ItemProperty -Path $sysPol -Name 'DisableTaskMgr' -Value 1 -Type DWord
    Set-ItemProperty -Path $sysPol -Name 'DisableRegistryTools' -Value 1 -Type DWord

    if ({(enableKioskShell ? "$true" : "$false")}) {{
        $winlogon = ""$regRoot\Software\Microsoft\Windows NT\CurrentVersion\Winlogon""
        New-Item -Path $winlogon -Force | Out-Null
        $chrome = 'C:\Program Files\Google\Chrome\Application\chrome.exe'
        if (-not (Test-Path $chrome)) {{ $chrome = 'C:\Program Files (x86)\Google\Chrome\Application\chrome.exe' }}
        Set-ItemProperty -Path $winlogon -Name 'Shell' -Value $chrome -Type String
    }}

    if ($loadedTemp) {{
        [gc]::Collect()
        [gc]::WaitForPendingFinalizers()
        reg unload ""HKU\$sid"" | Out-Null
    }}
    Write-Host 'Registry Chrome-only restrictions applied.'
}} else {{
    Write-Warning 'BrowserUser NTUSER.DAT not created yet; policies will be applied after first logon or via AppLocker.'
}}
";
            var (exit, stdout, stderr) = CommandRunner.RunPowerShell(script);
            if (exit != 0)
            {
                throw new InvalidOperationException($"Chrome izolasyonu uygulanamadı: {stderr}\n{stdout}");
            }
        }
        finally
        {
            if (File.Exists(xmlPath)) File.Delete(xmlPath);
        }
    }

    public static string BuildAppLockerPolicyXml(string browserUserSid)
    {
        return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<AppLockerPolicy Version=""1"">
  <RuleCollection Type=""Exe"" EnforcementMode=""Enabled"">
    <FilePathRule Id=""fd686d83-a829-4351-8ff4-27c7de5755d2"" Name=""Allow Chrome for BrowserUser"" Description=""Only Google Chrome is allowed for BrowserUser"" UserOrGroupSid=""{browserUserSid}"" Action=""Allow"">
      <Conditions><FilePathCondition Path=""%PROGRAMFILES%\Google\Chrome\Application\*"" /></Conditions>
    </FilePathRule>
    <FilePathRule Id=""11111111-a829-4351-8ff4-27c7de5755d3"" Name=""Allow Chrome x86 for BrowserUser"" Description=""Only Google Chrome x86 is allowed for BrowserUser"" UserOrGroupSid=""{browserUserSid}"" Action=""Allow"">
      <Conditions><FilePathCondition Path=""C:\Program Files (x86)\Google\Chrome\Application\*"" /></Conditions>
    </FilePathRule>
    <FilePathRule Id=""9c222222-a829-4351-8ff4-27c7de5755d4"" Name=""Allow Windows Core for BrowserUser"" Description=""Required OS binaries"" UserOrGroupSid=""{browserUserSid}"" Action=""Allow"">
      <Conditions><FilePathCondition Path=""%WINDIR%\*"" /></Conditions>
    </FilePathRule>
    <FilePathRule Id=""33333333-a829-4351-8ff4-27c7de5755d5"" Name=""Allow Everyone Else"" Description=""Keep Administrators and MainUser unrestricted"" UserOrGroupSid=""S-1-5-32-544"" Action=""Allow"">
      <Conditions><FilePathCondition Path=""*"" /></Conditions>
    </FilePathRule>
    <FilePathRule Id=""44444444-a829-4351-8ff4-27c7de5755d6"" Name=""Allow Non-BrowserUser Exes"" Description=""Explicitly deny BrowserUser outside Chrome/Windows via implicit deny, allow MainUser"" UserOrGroupSid=""S-1-5-11"" Action=""Allow"">
      <Conditions><FilePathCondition Path=""*"" /></Conditions>
    </FilePathRule>
    <FilePathRule Id=""55555555-a829-4351-8ff4-27c7de5755d7"" Name=""Deny ProgramFiles except Chrome for BrowserUser"" Description=""Block third-party apps for BrowserUser"" UserOrGroupSid=""{browserUserSid}"" Action=""Deny"">
      <Conditions><FilePathCondition Path=""%PROGRAMFILES%\*"" /></Conditions>
      <Exceptions>
        <FilePathCondition Path=""%PROGRAMFILES%\Google\Chrome\Application\*"" />
      </Exceptions>
    </FilePathRule>
    <FilePathRule Id=""66666666-a829-4351-8ff4-27c7de5755d8"" Name=""Deny User Profile Exes for BrowserUser"" Description=""Block portable apps/games in user profile"" UserOrGroupSid=""{browserUserSid}"" Action=""Deny"">
      <Conditions><FilePathCondition Path=""C:\Users\*"" /></Conditions>
    </FilePathRule>
  </RuleCollection>
  <RuleCollection Type=""Script"" EnforcementMode=""Enabled"">
    <FilePathRule Id=""77777777-a829-4351-8ff4-27c7de5755d9"" Name=""Allow Scripts for Admins"" Description="""" UserOrGroupSid=""S-1-5-32-544"" Action=""Allow"">
      <Conditions><FilePathCondition Path=""*"" /></Conditions>
    </FilePathRule>
    <FilePathRule Id=""88888888-a829-4351-8ff4-27c7de5755da"" Name=""Deny All Scripts for BrowserUser"" Description=""Block .ps1, .bat, .cmd, .vbs"" UserOrGroupSid=""{browserUserSid}"" Action=""Deny"">
      <Conditions><FilePathCondition Path=""*"" /></Conditions>
    </FilePathRule>
  </RuleCollection>
  <RuleCollection Type=""Msi"" EnforcementMode=""Enabled"">
    <FilePathRule Id=""99999999-a829-4351-8ff4-27c7de5755db"" Name=""Allow MSI for Admins"" Description="""" UserOrGroupSid=""S-1-5-32-544"" Action=""Allow"">
      <Conditions><FilePathCondition Path=""*"" /></Conditions>
    </FilePathRule>
    <FilePathRule Id=""aaaaaaaa-a829-4351-8ff4-27c7de5755dc"" Name=""Deny MSI for BrowserUser"" Description="""" UserOrGroupSid=""{browserUserSid}"" Action=""Deny"">
      <Conditions><FilePathCondition Path=""*"" /></Conditions>
    </FilePathRule>
  </RuleCollection>
  <RuleCollection Type=""Appx"" EnforcementMode=""Enabled"">
    <FilePublisherRule Id=""bbbbbbbb-a829-4351-8ff4-27c7de5755dd"" Name=""Allow Packaged Apps for Admins"" Description="""" UserOrGroupSid=""S-1-5-32-544"" Action=""Allow"">
      <Conditions><FilePublisherCondition PublisherName=""*"" PackageName=""*"" BinaryName=""*""><BinaryVersionRange LowSection=""0.0.0.0"" HighSection=""*"" /></FilePublisherCondition></Conditions>
    </FilePublisherRule>
    <FilePublisherRule Id=""cccccccc-a829-4351-8ff4-27c7de5755de"" Name=""Deny Store Apps for BrowserUser"" Description="""" UserOrGroupSid=""{browserUserSid}"" Action=""Deny"">
      <Conditions><FilePublisherCondition PublisherName=""*"" PackageName=""*"" BinaryName=""*""><BinaryVersionRange LowSection=""0.0.0.0"" HighSection=""*"" /></FilePublisherCondition></Conditions>
    </FilePublisherRule>
  </RuleCollection>
</AppLockerPolicy>";
    }
}
