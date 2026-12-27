using PcAccessControl.Shared;

namespace PcAccessControl.Backend.Data;

public sealed class ManagedPc
{
    public string Id { get; set; } = default!;
    public string MachineName { get; set; } = default!;
    public string AgentSecretHash { get; set; } = default!;
    public string SigningSecret { get; set; } = default!;
    public bool IsOnline { get; set; }
    public SessionState CurrentState { get; set; } = SessionState.Offline;
    public string? ActiveWindowsUser { get; set; }
    public int RemainingSeconds { get; set; }
    public string? RemainingSecondsDateLocal { get; set; }
    public int? GraceSecondsRemaining { get; set; }
    public bool UnlimitedMode { get; set; }
    public string? UnlimitedModeByAdminName { get; set; }
    public DateTimeOffset? UnlimitedModeChangedAtUtc { get; set; }
    public DateTimeOffset? LastHeartbeatAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public List<ScheduleRule> ScheduleRules { get; set; } = new();
    public List<AccessRequest> AccessRequests { get; set; } = new();
    public List<SessionUsageLog> UsageLogs { get; set; } = new();
    public List<AuditLog> AuditLogs { get; set; } = new();
}

public sealed class AdminUser
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = default!;
    public string DeviceIdentifier { get; set; } = default!;
    public string? ApnsDeviceToken { get; set; }
    public string RefreshTokenHash { get; set; } = default!;
    public DateTimeOffset RefreshTokenExpiresAtUtc { get; set; }
    public string? PreviousRefreshTokenHash { get; set; }
    public DateTimeOffset? PreviousRefreshTokenGraceUntilUtc { get; set; }
    public string SigningSecret { get; set; } = default!;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset PairedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSeenAtUtc { get; set; }
}

public sealed class InviteCode
{
    public Guid Id { get; set; }
    public string Code { get; set; } = default!;
    public string? Label { get; set; }
    public Guid? CreatedByAdminId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? UsedAtUtc { get; set; }
    public Guid? UsedByAdminId { get; set; }
}

public sealed class ScheduleRule
{
    public Guid Id { get; set; }
    public string PcId { get; set; } = default!;
    public ManagedPc Pc { get; set; } = default!;
    public DayOfWeek DayOfWeek { get; set; }
    public bool IsAllowed { get; set; }
    public string AllowedStartTime { get; set; } = "09:00";
    public string AllowedEndTime { get; set; } = "22:00";
    public int DailyLimitMinutes { get; set; }
    public bool RequireApprovalOnLogin { get; set; } = true;
}

public sealed class AccessRequest
{
    public Guid Id { get; set; }
    public string PcId { get; set; } = default!;
    public ManagedPc Pc { get; set; } = default!;
    public AccessRequestType Type { get; set; }
    public AccessRequestStatus Status { get; set; } = AccessRequestStatus.Pending;
    public string WindowsUserName { get; set; } = default!;
    public int RequestedMinutes { get; set; }
    public int? ApprovedMinutes { get; set; }
    public string? UserNote { get; set; }
    public Guid? ResolvedByAdminId { get; set; }
    public string? ResolvedByAdminName { get; set; }
    public string? AdminNote { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAtUtc { get; set; }
}

public sealed class SessionUsageLog
{
    public Guid Id { get; set; }
    public string PcId { get; set; } = default!;
    public ManagedPc Pc { get; set; } = default!;
    public string DateLocal { get; set; } = default!; // YYYY-MM-DD in configured timezone
    public string WindowsUserName { get; set; } = default!;
    public int TotalUsedMinutes { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AuditLog
{
    public Guid Id { get; set; }
    public string PcId { get; set; } = default!;
    public ManagedPc Pc { get; set; } = default!;
    public ActorType ActorType { get; set; }
    public string ActorName { get; set; } = default!;
    public string Action { get; set; } = default!;
    public string Details { get; set; } = default!;
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
}
