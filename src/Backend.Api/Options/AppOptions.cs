namespace PcAccessControl.Backend.Options;

public sealed class SecurityOptions
{
    public const string SectionName = "Security";
    public string ApiKey { get; set; } = string.Empty;
    public string JwtSigningKey { get; set; } = string.Empty;
    public string JwtIssuer { get; set; } = "PcAccessControl.Backend";
    public string JwtAudience { get; set; } = "PcAccessControl.Clients";
    public int AccessTokenMinutes { get; set; } = 1440;
    public int RefreshTokenDays { get; set; } = 365;
    public int MaxAdmins { get; set; } = 2;
    public string BootstrapInviteCode { get; set; } = "EBV-2026-INIT";
    public bool EnforceHmacSignature { get; set; } = false;
    public int TimestampToleranceSeconds { get; set; } = 300;
}

public sealed class AgentBootstrapOptions
{
    public const string SectionName = "AgentBootstrap";
    public string DefaultPcId { get; set; } = "ev-oyun-pc";
    public string DefaultMachineName { get; set; } = "EV-OYUN-PC";
    public string DefaultAgentSecret { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = "Europe/Istanbul";
}

public sealed class ApnsOptions
{
    public const string SectionName = "Apns";
    public bool Enabled { get; set; } = false;
    public string TeamId { get; set; } = string.Empty;
    public string KeyId { get; set; } = string.Empty;
    public string BundleId { get; set; } = "com.zahit.pcaccesscontrol";
    public string P8PrivateKeyPath { get; set; } = string.Empty;
    public string P8PrivateKeyBase64 { get; set; } = string.Empty;
    public bool UseSandbox { get; set; } = true;
}
