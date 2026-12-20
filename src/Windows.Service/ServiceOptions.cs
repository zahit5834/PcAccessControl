namespace PcAccessControl.WindowsService;

public sealed class ServiceOptions
{
    public const string SectionName = "PcAccessService";
    public string ServerUrl { get; set; } = "http://156.233.71.74:5858";
    public string HubUrl { get; set; } = "http://156.233.71.74:5858/hubs/control";
    public string ApiKey { get; set; } = string.Empty;
    public string PcId { get; set; } = "ev-oyun-pc";
    public string AgentSecret { get; set; } = string.Empty;
    public string MainUserName { get; set; } = "MainUser";
    public string BrowserUserName { get; set; } = "BrowserUser";
    public string DataDirectory { get; set; } = @"C:\ProgramData\PcAccessControl";
    public string TrayAppExePath { get; set; } = @"C:\Program Files\PcAccessControl\TrayApp\PcAccessControl.TrayApp.exe";
    public int ShutdownGraceSeconds { get; set; } = 60;
    public string TimeZoneId { get; set; } = "Turkey Standard Time";
}
