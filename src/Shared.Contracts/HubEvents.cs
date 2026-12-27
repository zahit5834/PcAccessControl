namespace PcAccessControl.Shared;

public static class HubEvents
{
    public const string HubPath = "/hubs/control";

    // Server methods invoked by Windows Agent
    public const string ReportAgentState = "ReportAgentState";
    public const string RequestLoginApproval = "RequestLoginApproval";
    public const string RequestTimeExtension = "RequestTimeExtension";
    public const string NotifyShutdownInitiated = "NotifyShutdownInitiated";

    // Client methods pushed to Windows Agent
    public const string GrantSession = "GrantSession";
    public const string DenySession = "DenySession";
    public const string AddTime = "AddTime";
    public const string AdjustTime = "AdjustTime";
    public const string SetRemainingTime = "SetRemainingTime";
    public const string SetUnlimitedMode = "SetUnlimitedMode";
    public const string RulesUpdated = "RulesUpdated";
    public const string ForceLock = "ForceLock";
    public const string ForceShutdown = "ForceShutdown";

    // Client methods pushed to iOS Admins
    public const string PcStatusUpdated = "PcStatusUpdated";
    public const string PendingRequestCreated = "PendingRequestCreated";
    public const string RequestResolved = "RequestResolved";
    public const string RuleViolationAlert = "RuleViolationAlert";
    public const string AuditLogCreated = "AuditLogCreated";
}
