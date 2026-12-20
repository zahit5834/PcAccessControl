namespace PcAccessControl.Shared;

public enum SessionState
{
    Offline = 0,
    Idle = 1,
    BrowserOnly = 2,
    PendingApproval = 3,
    ActiveApproved = 4,
    UnlimitedMode = 5,
    ShuttingDown = 6,
    Locked = 7,
    Denied = 8
}

public enum AccessRequestType
{
    LoginApproval = 0,
    TimeExtension = 1
}

public enum AccessRequestStatus
{
    Pending = 0,
    Approved = 1,
    ApprovedModified = 2,
    Denied = 3,
    Expired = 4,
    AutoBlockedByRule = 5
}

public enum ActorType
{
    Admin = 0,
    Agent = 1,
    System = 2
}
