namespace PcAccessControl.Shared;

public static class IpcConstants
{
    public const string PipeName = "PcAccessControl_IPC";
}

public static class IpcMessageTypes
{
    public const string TrayState = "TrayState";
    public const string Toast = "Toast";
    public const string TrayHello = "TrayHello";
    public const string TrayTimeExtension = "TrayTimeExtension";
    public const string TrayResendApproval = "TrayResendApproval";
    public const string TraySignOut = "TraySignOut";
}

public sealed record IpcEnvelope(
    string Type,
    string PayloadJson
);

public sealed record TrayStatePayload(
    SessionState SessionState,
    int RemainingSeconds,
    int? GraceSecondsRemaining,
    bool UnlimitedMode,
    string? ActiveUser,
    bool ShowLockOverlay,
    string LockTitle,
    string LockMessage,
    bool CanRequestTime,
    bool IsBackendConnected
);

public sealed record ToastPayload(
    string Title,
    string Message,
    bool IsUrgent,
    string Tag
);

public sealed record TrayHelloPayload(
    int SessionId,
    string UserName
);

public sealed record TrayTimeExtensionPayload(
    int RequestedMinutes,
    string? Note
);

public sealed record TrayResendApprovalPayload(
    string? Note
);

public sealed record TraySignOutPayload(
    string? Reason
);
