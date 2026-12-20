using System.Text.Json;

namespace PcAccessControl.Installer;

public static class ServiceInstaller
{
    public const string ServiceName = "PcAccessControlService";
    public const string WatchdogTaskName = "PcAccessControlWatchdog";

    public static void InstallAndHardenService(
        string installRoot,
        string dataDir,
        string serverUrl,
        string hubUrl,
        string apiKey,
        string pcId,
        string agentSecret,
        string mainUser,
        string browserUser)
    {
        var serviceExe = Path.Combine(installRoot, "Service", "PcAccessControl.WindowsService.exe");
        var trayExe = Path.Combine(installRoot, "TrayApp", "PcAccessControl.TrayApp.exe");

        if (!File.Exists(serviceExe))
        {
            throw new FileNotFoundException($"Servis ikilisi bulunamadı: {serviceExe}");
        }

        Directory.CreateDirectory(dataDir);

        // Write runtime configuration for the Windows Service
        var configObj = new
        {
            PcAccessService = new
            {
                ServerUrl = serverUrl,
                HubUrl = hubUrl,
                ApiKey = apiKey,
                PcId = pcId,
                AgentSecret = agentSecret,
                MainUserName = mainUser,
                BrowserUserName = browserUser,
                DataDirectory = dataDir,
                TrayAppExePath = trayExe,
                ShutdownGraceSeconds = 60,
                TimeZoneId = "Turkey Standard Time"
            }
        };

        var appSettingsPath = Path.Combine(installRoot, "Service", "appsettings.json");
        File.WriteAllText(appSettingsPath, JsonSerializer.Serialize(configObj, new JsonSerializerOptions { WriteIndented = true }));

        var script = $@"
$ErrorActionPreference = 'Stop'
$svcName = '{ServiceName}'
$svcExe = '{serviceExe}'
$trayExe = '{trayExe}'
$installRoot = '{installRoot}'
$dataDir = '{dataDir}'

# 1. NTFS ACL protection (Standard Users cannot modify binaries or ProgramData state)
icacls ""$installRoot"" /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
icacls ""$dataDir"" /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null

# 2. Create or update LocalSystem Windows Service
if (Get-Service -Name $svcName -ErrorAction SilentlyContinue) {{
    sc.exe stop $svcName | Out-Null
    Start-Sleep -Seconds 2
    sc.exe delete $svcName | Out-Null
    Start-Sleep -Seconds 1
}}

sc.exe create $svcName binPath= ""`""$svcExe`"""" start= auto obj= LocalSystem DisplayName= ""PC Erişim Kontrol Servisi"" | Out-Null
sc.exe description $svcName ""Ebeveyn / Kardeş uzaktan oturum ve süre kontrol servisi"" | Out-Null

# 3. Service Recovery (Automatic restart on failure)
sc.exe failure $svcName reset= 86400 actions= restart/3000/restart/5000/restart/10000 | Out-Null
sc.exe failureflag $svcName 1 | Out-Null

# 4. SDDL Security Descriptor: SYSTEM & Administrators Full Control; Standard Users (BU/IU) Read/Query only (cannot stop/pause/delete)
sc.exe sdset $svcName ""D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)"" | Out-Null

# 5. Watchdog Scheduled Task running as SYSTEM every 1 minute + on boot
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ""-NoProfile -WindowStyle Hidden -Command `""if ((Get-Service -Name '$svcName').Status -ne 'Running') {{ Start-Service -Name '$svcName' }}`""""
$triggerBoot = New-ScheduledTaskTrigger -AtStartup
$triggerRep = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 1)
$principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
Register-ScheduledTask -TaskName '{WatchdogTaskName}' -Action $action -Trigger @($triggerBoot, $triggerRep) -Principal $principal -Force | Out-Null

# 6. TrayApp HKLM Run key for user sessions
if (Test-Path $trayExe) {{
    Set-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' -Name 'PcAccessControlTray' -Value ""`""$trayExe`""""
}}

Start-Service -Name $svcName
";
        var (exit, stdout, stderr) = CommandRunner.RunPowerShell(script);
        if (exit != 0)
        {
            throw new InvalidOperationException($"Servis kurulumu başarısız: {stderr}\n{stdout}");
        }
    }

    public static void UninstallServiceAndHardening(string browserUser, bool deleteBrowserUser)
    {
        var script = $@"
$ErrorActionPreference = 'Continue'
$svcName = '{ServiceName}'
if (Get-Service -Name $svcName -ErrorAction SilentlyContinue) {{
    sc.exe sdset $svcName ""D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPWPDTLOCRRC;;;SY)"" | Out-Null
    sc.exe stop $svcName | Out-Null
    Start-Sleep -Seconds 2
    sc.exe delete $svcName | Out-Null
}}
Unregister-ScheduledTask -TaskName '{WatchdogTaskName}' -Confirm:$false -ErrorAction SilentlyContinue
Remove-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' -Name 'PcAccessControlTray' -ErrorAction SilentlyContinue
if ({(deleteBrowserUser ? "$true" : "$false")}) {{
    Remove-LocalUser -Name '{browserUser}' -ErrorAction SilentlyContinue
}}
";
        CommandRunner.RunPowerShell(script);
    }
}
