namespace PcAccessControl.Shared;

// --- Auth & Pairing ---

public sealed record PairAdminRequest(
    string InviteCode,
    string DisplayName,
    string DeviceIdentifier,
    string? ApnsDeviceToken = null
);

public sealed record PairAdminResponse(
    Guid AdminId,
    string DisplayName,
    string AccessToken,
    string RefreshToken,
    string SigningSecret,
    DateTimeOffset ExpiresAtUtc
);

public sealed record RefreshTokenRequest(
    string RefreshToken,
    string DeviceIdentifier
);

public sealed record RefreshTokenResponse(
    Guid AdminId,
    string DisplayName,
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAtUtc
);

public sealed record CreateInviteRequest(
    string? Label = null,
    int ExpiresInMinutes = 60
);

public sealed record CreateInviteResponse(
    string Code,
    DateTimeOffset ExpiresAtUtc
);

public sealed record UpdateApnsTokenRequest(
    string ApnsDeviceToken
);

public sealed record AgentAuthRequest(
    string PcId,
    string MachineName,
    string AgentSecret
);

public sealed record AgentAuthResponse(
    string PcId,
    string AccessToken,
    string SigningSecret,
    DateTimeOffset ExpiresAtUtc
);

public sealed record AdminSummaryDto(
    Guid Id,
    string DisplayName,
    string DeviceIdentifier,
    bool HasApnsToken,
    bool IsActive,
    DateTimeOffset PairedAtUtc,
    DateTimeOffset? LastSeenAtUtc
);

// --- PC Status & Commands ---

public sealed record PcStatusDto(
    string PcId,
    string MachineName,
    bool IsOnline,
    SessionState CurrentState,
    string? ActiveWindowsUser,
    int RemainingSeconds,
    int? GraceSecondsRemaining,
    bool UnlimitedMode,
    string? UnlimitedModeByAdminName,
    DateTimeOffset? UnlimitedModeChangedAtUtc,
    DateTimeOffset? LastHeartbeatAtUtc,
    int TodayUsedMinutes,
    bool RuleAllowsNow,
    string? RuleStatusMessage
);

public sealed record AgentHeartbeatDto(
    string PcId,
    string MachineName,
    SessionState CurrentState,
    string? ActiveWindowsUser,
    int RemainingSeconds,
    int? GraceSecondsRemaining,
    bool UnlimitedMode,
    int TodayUsedMinutes
);

public sealed record SetUnlimitedModeRequest(
    bool Enabled,
    string? Note = null
);

public sealed record AdjustTimeRequest(
    int DeltaMinutes,
    string? Note = null
);

public sealed record SetRemainingTimeRequest(
    int Minutes,
    string? Note = null
);

public sealed record ForceActionRequest(
    string? Reason = null
);

// --- Schedule Rules ---

public sealed record ScheduleRuleDto(
    DayOfWeek DayOfWeek,
    bool IsAllowed,
    string AllowedStartTime,
    string AllowedEndTime,
    int DailyLimitMinutes,
    bool RequireApprovalOnLogin
);

public sealed record UpdateScheduleRulesRequest(
    List<ScheduleRuleDto> Rules
);

// --- Access Requests ---

public sealed record LoginApprovalRequestDto(
    string PcId,
    string WindowsUserName,
    string? Note = null
);

public sealed record TimeExtensionRequestDto(
    string PcId,
    string WindowsUserName,
    int RequestedMinutes,
    string? Note = null
);

public sealed record AccessRequestDto(
    Guid Id,
    string PcId,
    AccessRequestType Type,
    AccessRequestStatus Status,
    string WindowsUserName,
    int RequestedMinutes,
    int? ApprovedMinutes,
    string? UserNote,
    Guid? ResolvedByAdminId,
    string? ResolvedByAdminName,
    string? AdminNote,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ResolvedAtUtc
);

public sealed record ApproveRequestDto(
    int? ApprovedMinutes = null,
    string? Note = null
);

public sealed record DenyRequestDto(
    string? Note = null
);

// --- SignalR Payloads ---

public sealed record SessionGrantCommand(
    Guid? RequestId,
    int GrantedMinutes,
    bool IsTimeAddition,
    string? ApprovedByAdminName,
    string? Note
);

public sealed record SessionDenyCommand(
    Guid? RequestId,
    string? DeniedByAdminName,
    string Reason,
    bool SignOutUser
);

public sealed record UnlimitedModeCommand(
    bool Enabled,
    string ChangedByAdminName
);

public sealed record AdjustTimeCommand(
    int DeltaMinutes,
    string ChangedByAdminName,
    string? Note
);

public sealed record SetRemainingTimeCommand(
    int Minutes,
    string ChangedByAdminName,
    string? Note
);

public sealed record RuleViolationAlertDto(
    string PcId,
    string WindowsUserName,
    string Reason,
    DateTimeOffset OccurredAtUtc
);

// --- Audit Logs ---

public sealed record AuditLogDto(
    Guid Id,
    string PcId,
    ActorType ActorType,
    string ActorName,
    string Action,
    string Details,
    DateTimeOffset TimestampUtc
);
