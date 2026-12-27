using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Hubs;
using PcAccessControl.Shared;

namespace PcAccessControl.Backend.Services;

public sealed record OperationResult<T>(bool Success, int StatusCode, string? Error, T? Data);

public sealed class ControlOrchestrator
{
    private readonly AppDbContext _db;
    private readonly IHubContext<ControlHub> _hub;
    private readonly IApnsPushService _apns;
    private readonly ScheduleEvaluator _evaluator;

    public ControlOrchestrator(
        AppDbContext db,
        IHubContext<ControlHub> hub,
        IApnsPushService apns,
        ScheduleEvaluator evaluator)
    {
        _db = db;
        _hub = hub;
        _apns = apns;
        _evaluator = evaluator;
    }

    public static string PcGroup(string pcId) => $"pc:{pcId}";
    public const string AdminsGroup = "admins";

    public async Task<PcStatusDto?> BuildPcStatusAsync(string pcId, CancellationToken ct = default)
    {
        var pc = await _db.ManagedPcs
            .Include(p => p.ScheduleRules)
            .FirstOrDefaultAsync(p => p.Id == pcId, ct);

        if (pc is null)
        {
            return null;
        }

        if (ResetStaleDailyRemainingIfNeeded(pc))
        {
            await _db.SaveChangesAsync(ct);
        }

        var dateKey = _evaluator.CurrentLocalDateKey;
        var todayUsed = await _db.SessionUsageLogs
            .Where(u => u.PcId == pcId && u.DateLocal == dateKey)
            .Select(u => u.TotalUsedMinutes)
            .FirstOrDefaultAsync(ct);

        var eval = _evaluator.Evaluate(pc.ScheduleRules, todayUsed);

        return new PcStatusDto(
            pc.Id,
            pc.MachineName,
            pc.IsOnline,
            pc.CurrentState,
            pc.ActiveWindowsUser,
            pc.RemainingSeconds,
            pc.GraceSecondsRemaining,
            pc.UnlimitedMode,
            pc.UnlimitedModeByAdminName,
            pc.UnlimitedModeChangedAtUtc,
            pc.LastHeartbeatAtUtc,
            todayUsed,
            eval.IsAllowed || pc.UnlimitedMode,
            pc.UnlimitedMode ? "Ben Oynuyorum (Süresiz Mod) aktif" : eval.Reason
        );
    }

    public async Task BroadcastPcStatusAsync(string pcId, CancellationToken ct = default)
    {
        var dto = await BuildPcStatusAsync(pcId, ct);
        if (dto is not null)
        {
            await _hub.Clients.Group(AdminsGroup).SendAsync(HubEvents.PcStatusUpdated, dto, ct);
        }
    }

    public async Task<AuditLogDto> AddAuditAsync(
        string pcId,
        ActorType actorType,
        string actorName,
        string action,
        string details,
        CancellationToken ct = default)
    {
        var log = new AuditLog
        {
            Id = Guid.NewGuid(),
            PcId = pcId,
            ActorType = actorType,
            ActorName = actorName,
            Action = action,
            Details = details,
            TimestampUtc = DateTimeOffset.UtcNow
        };
        _db.AuditLogs.Add(log);
        await _db.SaveChangesAsync(ct);

        var dto = ToDto(log);
        await _hub.Clients.Group(AdminsGroup).SendAsync(HubEvents.AuditLogCreated, dto, ct);
        return dto;
    }

    public async Task HandleAgentHeartbeatAsync(AgentHeartbeatDto dto, CancellationToken ct = default)
    {
        var pc = await _db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == dto.PcId, ct);
        if (pc is null)
        {
            return;
        }

        var dateKey = _evaluator.CurrentLocalDateKey;
        pc.IsOnline = true;
        pc.MachineName = string.IsNullOrWhiteSpace(dto.MachineName) ? pc.MachineName : dto.MachineName;
        pc.CurrentState = dto.CurrentState;
        pc.ActiveWindowsUser = dto.ActiveWindowsUser;
        pc.RemainingSeconds = dto.RemainingSeconds;
        pc.RemainingSecondsDateLocal = dateKey;
        pc.GraceSecondsRemaining = dto.GraceSecondsRemaining;
        pc.LastHeartbeatAtUtc = DateTimeOffset.UtcNow;
        if (!string.IsNullOrWhiteSpace(dto.ActiveWindowsUser) && dto.TodayUsedMinutes > 0)
        {
            var usage = await _db.SessionUsageLogs.FirstOrDefaultAsync(
                u => u.PcId == pc.Id && u.DateLocal == dateKey && u.WindowsUserName == dto.ActiveWindowsUser,
                ct);
            if (usage is null)
            {
                _db.SessionUsageLogs.Add(new SessionUsageLog
                {
                    Id = Guid.NewGuid(),
                    PcId = pc.Id,
                    DateLocal = dateKey,
                    WindowsUserName = dto.ActiveWindowsUser,
                    TotalUsedMinutes = dto.TodayUsedMinutes,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });
            }
            else if (dto.TodayUsedMinutes > usage.TotalUsedMinutes)
            {
                usage.TotalUsedMinutes = dto.TodayUsedMinutes;
                usage.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
        }

        await _db.SaveChangesAsync(ct);
        await BroadcastPcStatusAsync(pc.Id, ct);
    }

    public async Task<AccessRequestDto?> HandleLoginApprovalRequestAsync(LoginApprovalRequestDto request, CancellationToken ct = default)
    {
        var pc = await _db.ManagedPcs
            .Include(p => p.ScheduleRules)
            .FirstOrDefaultAsync(p => p.Id == request.PcId, ct);
        if (pc is null)
        {
            return null;
        }

        if (pc.UnlimitedMode)
        {
            await _hub.Clients.Group(PcGroup(pc.Id)).SendAsync(
                HubEvents.SetUnlimitedMode,
                new UnlimitedModeCommand(true, pc.UnlimitedModeByAdminName ?? "Admin"),
                ct);
            await AddAuditAsync(pc.Id, ActorType.System, "Sistem", "Süresiz Mod Girişi",
                $"{request.WindowsUserName} süresiz mod açıkken giriş yaptı.", ct);
            return null;
        }

        var dateKey = _evaluator.CurrentLocalDateKey;
        var todayUsed = await _db.SessionUsageLogs
            .Where(u => u.PcId == pc.Id && u.DateLocal == dateKey && u.WindowsUserName == request.WindowsUserName)
            .Select(u => u.TotalUsedMinutes)
            .FirstOrDefaultAsync(ct);

        var eval = _evaluator.Evaluate(pc.ScheduleRules, todayUsed);
        if (!eval.IsAllowed)
        {
            var blocked = new AccessRequest
            {
                Id = Guid.NewGuid(),
                PcId = pc.Id,
                Type = AccessRequestType.LoginApproval,
                Status = AccessRequestStatus.AutoBlockedByRule,
                WindowsUserName = request.WindowsUserName,
                RequestedMinutes = 0,
                UserNote = request.Note,
                AdminNote = eval.Reason,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                ResolvedAtUtc = DateTimeOffset.UtcNow,
                ResolvedByAdminName = "Kural Motoru"
            };
            _db.AccessRequests.Add(blocked);
            pc.CurrentState = SessionState.Denied;
            await _db.SaveChangesAsync(ct);

            await _hub.Clients.Group(PcGroup(pc.Id)).SendAsync(
                HubEvents.DenySession,
                new SessionDenyCommand(blocked.Id, "Kural Motoru", eval.Reason, SignOutUser: true),
                ct);

            var alert = new RuleViolationAlertDto(pc.Id, request.WindowsUserName, eval.Reason, DateTimeOffset.UtcNow);
            await _hub.Clients.Group(AdminsGroup).SendAsync(HubEvents.RuleViolationAlert, alert, ct);
            await AddAuditAsync(pc.Id, ActorType.System, "Kural Motoru", "Kural Dışı Giriş Engellendi",
                $"{request.WindowsUserName}: {eval.Reason}", ct);

            await _apns.SendToAllAdminsAsync(
                "Kural Dışı Giriş Engellendi",
                $"{request.WindowsUserName} giriş yapmaya çalıştı: {eval.Reason}",
                "RULE_VIOLATION",
                new Dictionary<string, object?> { ["pcId"] = pc.Id, ["type"] = "RuleViolation" },
                ct);

            await BroadcastPcStatusAsync(pc.Id, ct);
            return ToDto(blocked);
        }

        if (!eval.RequireApprovalOnLogin)
        {
            var autoMinutes = Math.Clamp(eval.SuggestedGrantMinutes, 1, 720);
            pc.RemainingSeconds = autoMinutes * 60;
            pc.RemainingSecondsDateLocal = _evaluator.CurrentLocalDateKey;
            pc.GraceSecondsRemaining = null;
            pc.CurrentState = SessionState.ActiveApproved;
            pc.ActiveWindowsUser = request.WindowsUserName;
            await _db.SaveChangesAsync(ct);

            await _hub.Clients.Group(PcGroup(pc.Id)).SendAsync(
                HubEvents.GrantSession,
                new SessionGrantCommand(null, autoMinutes, IsTimeAddition: false, "Kural Motoru",
                    "Kural gereği onay istemeden otomatik oturum açma izni verildi."),
                ct);

            await AddAuditAsync(pc.Id, ActorType.System, "Kural Motoru", "Otomatik Oturum İzni",
                $"{request.WindowsUserName} için {autoMinutes} dk otomatik izin verildi (onay gerekmiyor).", ct);
            await BroadcastPcStatusAsync(pc.Id, ct);
            return null;
        }

        // Expire any stale pending login approvals for the same PC to avoid duplicates
        var stalePending = await _db.AccessRequests
            .Where(r => r.PcId == pc.Id && r.Type == AccessRequestType.LoginApproval && r.Status == AccessRequestStatus.Pending)
            .ToListAsync(ct);
        foreach (var old in stalePending)
        {
            old.Status = AccessRequestStatus.Expired;
            old.ResolvedAtUtc = DateTimeOffset.UtcNow;
        }

        var entity = new AccessRequest
        {
            Id = Guid.NewGuid(),
            PcId = pc.Id,
            Type = AccessRequestType.LoginApproval,
            Status = AccessRequestStatus.Pending,
            WindowsUserName = request.WindowsUserName,
            RequestedMinutes = eval.SuggestedGrantMinutes,
            UserNote = request.Note,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        _db.AccessRequests.Add(entity);
        pc.CurrentState = SessionState.PendingApproval;
        pc.ActiveWindowsUser = request.WindowsUserName;
        await _db.SaveChangesAsync(ct);

        var dto = ToDto(entity);
        await _hub.Clients.Group(AdminsGroup).SendAsync(HubEvents.PendingRequestCreated, dto, ct);
        await BroadcastPcStatusAsync(pc.Id, ct);

        await _apns.SendToAllAdminsAsync(
            "Oturum Açma Onayı Bekleniyor",
            $"{request.WindowsUserName} oturum açmak için onay bekliyor (Önerilen: {eval.SuggestedGrantMinutes} dk).",
            "LOGIN_APPROVAL",
            new Dictionary<string, object?> { ["requestId"] = entity.Id.ToString(), ["pcId"] = pc.Id, ["type"] = "LoginApproval" },
            ct);

        return dto;
    }

    public async Task<AccessRequestDto?> HandleTimeExtensionRequestAsync(TimeExtensionRequestDto request, CancellationToken ct = default)
    {
        var pc = await _db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == request.PcId, ct);
        if (pc is null)
        {
            return null;
        }

        var entity = new AccessRequest
        {
            Id = Guid.NewGuid(),
            PcId = pc.Id,
            Type = AccessRequestType.TimeExtension,
            Status = AccessRequestStatus.Pending,
            WindowsUserName = request.WindowsUserName,
            RequestedMinutes = Math.Clamp(request.RequestedMinutes, 5, 480),
            UserNote = request.Note,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        _db.AccessRequests.Add(entity);
        await _db.SaveChangesAsync(ct);

        var dto = ToDto(entity);
        await _hub.Clients.Group(AdminsGroup).SendAsync(HubEvents.PendingRequestCreated, dto, ct);
        await AddAuditAsync(pc.Id, ActorType.Agent, request.WindowsUserName, "Süre Talebi Gönderildi",
            $"{entity.RequestedMinutes} dk talep edildi. Not: {request.Note ?? "-"}", ct);

        await _apns.SendToAllAdminsAsync(
            "Süre Uzatma Talebi",
            $"{request.WindowsUserName} +{entity.RequestedMinutes} dakika ek süre istiyor." +
            (string.IsNullOrWhiteSpace(request.Note) ? string.Empty : $" Not: {request.Note}"),
            "TIME_EXTENSION",
            new Dictionary<string, object?> { ["requestId"] = entity.Id.ToString(), ["pcId"] = pc.Id, ["type"] = "TimeExtension" },
            ct);

        return dto;
    }

    public async Task<OperationResult<AccessRequestDto>> ApproveRequestAsync(
        Guid requestId,
        Guid adminId,
        string adminName,
        ApproveRequestDto dto,
        CancellationToken ct = default)
    {
        var req = await _db.AccessRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (req is null)
        {
            return new(false, StatusCodes.Status404NotFound, "Talep bulunamadı.", null);
        }

        if (req.Status != AccessRequestStatus.Pending)
        {
            return new(false, StatusCodes.Status409Conflict,
                $"Bu talep zaten {req.ResolvedByAdminName ?? "diğer yönetici"} tarafından sonuçlandırılmış ({req.Status}).",
                ToDto(req));
        }

        var grantedMinutes = Math.Clamp(dto.ApprovedMinutes ?? req.RequestedMinutes, 1, 720);
        var isModified = grantedMinutes != req.RequestedMinutes;

        req.ApprovedMinutes = grantedMinutes;
        req.Status = isModified ? AccessRequestStatus.ApprovedModified : AccessRequestStatus.Approved;
        req.ResolvedByAdminId = adminId;
        req.ResolvedByAdminName = adminName;
        req.AdminNote = dto.Note;
        req.ResolvedAtUtc = DateTimeOffset.UtcNow;

        var pc = await _db.ManagedPcs.FirstAsync(p => p.Id == req.PcId, ct);
        ResetStaleDailyRemainingIfNeeded(pc);
        var isAddition = req.Type == AccessRequestType.TimeExtension;
        if (isAddition)
        {
            pc.RemainingSeconds += grantedMinutes * 60;
            pc.RemainingSecondsDateLocal = _evaluator.CurrentLocalDateKey;
            pc.GraceSecondsRemaining = null;
            if (pc.CurrentState == SessionState.ShuttingDown)
            {
                pc.CurrentState = SessionState.ActiveApproved;
            }
        }
        else
        {
            pc.RemainingSeconds = grantedMinutes * 60;
            pc.RemainingSecondsDateLocal = _evaluator.CurrentLocalDateKey;
            pc.GraceSecondsRemaining = null;
            pc.CurrentState = SessionState.ActiveApproved;
        }

        await _db.SaveChangesAsync(ct);

        var resultDto = ToDto(req);
        var hubEvent = isAddition ? HubEvents.AddTime : HubEvents.GrantSession;
        await _hub.Clients.Group(PcGroup(req.PcId)).SendAsync(
            hubEvent,
            new SessionGrantCommand(req.Id, grantedMinutes, isAddition, adminName, dto.Note),
            ct);

        await _hub.Clients.Group(AdminsGroup).SendAsync(HubEvents.RequestResolved, resultDto, ct);
        await BroadcastPcStatusAsync(req.PcId, ct);

        var actionTitle = req.Type == AccessRequestType.LoginApproval ? "Oturum Onaylandı" : "Ek Süre Onaylandı";
        await AddAuditAsync(req.PcId, ActorType.Admin, adminName, actionTitle,
            $"Talep: {req.RequestedMinutes} dk -> Onaylanan: {grantedMinutes} dk", ct);

        return new(true, StatusCodes.Status200OK, null, resultDto);
    }

    public async Task<OperationResult<AccessRequestDto>> DenyRequestAsync(
        Guid requestId,
        Guid adminId,
        string adminName,
        DenyRequestDto dto,
        CancellationToken ct = default)
    {
        var req = await _db.AccessRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (req is null)
        {
            return new(false, StatusCodes.Status404NotFound, "Talep bulunamadı.", null);
        }

        if (req.Status != AccessRequestStatus.Pending)
        {
            return new(false, StatusCodes.Status409Conflict,
                $"Bu talep zaten {req.ResolvedByAdminName ?? "diğer yönetici"} tarafından sonuçlandırılmış ({req.Status}).",
                ToDto(req));
        }

        req.Status = AccessRequestStatus.Denied;
        req.ResolvedByAdminId = adminId;
        req.ResolvedByAdminName = adminName;
        req.AdminNote = dto.Note;
        req.ResolvedAtUtc = DateTimeOffset.UtcNow;

        var pc = await _db.ManagedPcs.FirstAsync(p => p.Id == req.PcId, ct);
        if (req.Type == AccessRequestType.LoginApproval)
        {
            pc.CurrentState = SessionState.Denied;
        }

        await _db.SaveChangesAsync(ct);

        var resultDto = ToDto(req);
        var reason = string.IsNullOrWhiteSpace(dto.Note) ? "Yönetici tarafından reddedildi." : dto.Note;
        await _hub.Clients.Group(PcGroup(req.PcId)).SendAsync(
            HubEvents.DenySession,
            new SessionDenyCommand(req.Id, adminName, reason, SignOutUser: req.Type == AccessRequestType.LoginApproval),
            ct);

        await _hub.Clients.Group(AdminsGroup).SendAsync(HubEvents.RequestResolved, resultDto, ct);
        await BroadcastPcStatusAsync(req.PcId, ct);

        await AddAuditAsync(req.PcId, ActorType.Admin, adminName, "Talep Reddedildi",
            $"{req.Type}: {reason}", ct);

        return new(true, StatusCodes.Status200OK, null, resultDto);
    }

    public async Task<OperationResult<PcStatusDto>> SetUnlimitedModeAsync(
        string pcId,
        string adminName,
        SetUnlimitedModeRequest request,
        CancellationToken ct = default)
    {
        var pc = await _db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == pcId, ct);
        if (pc is null)
        {
            return new(false, StatusCodes.Status404NotFound, "PC bulunamadı.", null);
        }

        ResetStaleDailyRemainingIfNeeded(pc);
        pc.UnlimitedMode = request.Enabled;
        pc.UnlimitedModeByAdminName = adminName;
        pc.UnlimitedModeChangedAtUtc = DateTimeOffset.UtcNow;
        if (request.Enabled && pc.IsOnline)
        {
            pc.CurrentState = SessionState.UnlimitedMode;
            pc.GraceSecondsRemaining = null;
        }
        else if (!request.Enabled && pc.IsOnline && pc.CurrentState == SessionState.UnlimitedMode)
        {
            pc.CurrentState = pc.RemainingSeconds > 0
                ? SessionState.ActiveApproved
                : SessionState.PendingApproval;
        }

        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group(PcGroup(pcId)).SendAsync(
            HubEvents.SetUnlimitedMode,
            new UnlimitedModeCommand(request.Enabled, adminName),
            ct);

        await AddAuditAsync(pcId, ActorType.Admin, adminName,
            request.Enabled ? "Ben Oynuyorum Modu Açıldı" : "Ben Oynuyorum Modu Kapatıldı",
            request.Note ?? (request.Enabled ? "Süresiz ve kilitsiz mod aktif." : "Normal zaman kurallarına dönüldü."),
            ct);

        var status = await BuildPcStatusAsync(pcId, ct);
        await BroadcastPcStatusAsync(pcId, ct);
        return new(true, StatusCodes.Status200OK, null, status);
    }

    public async Task<OperationResult<PcStatusDto>> AdjustTimeAsync(
        string pcId,
        string adminName,
        AdjustTimeRequest request,
        CancellationToken ct = default)
    {
        var pc = await _db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == pcId, ct);
        if (pc is null)
        {
            return new(false, StatusCodes.Status404NotFound, "PC bulunamadı.", null);
        }

        ResetStaleDailyRemainingIfNeeded(pc);
        pc.RemainingSeconds = Math.Max(0, pc.RemainingSeconds + request.DeltaMinutes * 60);
        pc.RemainingSecondsDateLocal = _evaluator.CurrentLocalDateKey;
        if (pc.RemainingSeconds > 0 && !pc.UnlimitedMode && pc.CurrentState != SessionState.BrowserOnly)
        {
            pc.CurrentState = SessionState.ActiveApproved;
            pc.GraceSecondsRemaining = null;
        }

        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group(PcGroup(pcId)).SendAsync(
            HubEvents.AdjustTime,
            new AdjustTimeCommand(request.DeltaMinutes, adminName, request.Note),
            ct);

        await AddAuditAsync(pcId, ActorType.Admin, adminName, "Süre Güncellendi",
            $"{request.DeltaMinutes:+#;-#;0} dk uygulandı. Not: {request.Note ?? "-"}", ct);

        var status = await BuildPcStatusAsync(pcId, ct);
        await BroadcastPcStatusAsync(pcId, ct);
        return new(true, StatusCodes.Status200OK, null, status);
    }

    public async Task<OperationResult<PcStatusDto>> SetRemainingTimeAsync(
        string pcId,
        string adminName,
        SetRemainingTimeRequest request,
        CancellationToken ct = default)
    {
        var pc = await _db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == pcId, ct);
        if (pc is null)
        {
            return new(false, StatusCodes.Status404NotFound, "PC bulunamadı.", null);
        }

        var clampedMinutes = Math.Clamp(request.Minutes, 0, 720);
        pc.RemainingSeconds = clampedMinutes * 60;
        pc.RemainingSecondsDateLocal = _evaluator.CurrentLocalDateKey;

        if (clampedMinutes > 0 && !pc.UnlimitedMode && pc.CurrentState != SessionState.BrowserOnly)
        {
            pc.CurrentState = SessionState.ActiveApproved;
            pc.GraceSecondsRemaining = null;
        }
        else if (clampedMinutes == 0 && !pc.UnlimitedMode && pc.CurrentState == SessionState.ActiveApproved)
        {
            pc.CurrentState = SessionState.ShuttingDown;
            pc.GraceSecondsRemaining = 60;
        }

        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group(PcGroup(pcId)).SendAsync(
            HubEvents.SetRemainingTime,
            new SetRemainingTimeCommand(clampedMinutes, adminName, request.Note),
            ct);

        await AddAuditAsync(pcId, ActorType.Admin, adminName, "Kalan Süre Elle Ayarlandı",
            $"Kalan süre {clampedMinutes} dk olarak ayarlandı. Not: {request.Note ?? "-"}", ct);

        var status = await BuildPcStatusAsync(pcId, ct);
        await BroadcastPcStatusAsync(pcId, ct);
        return new(true, StatusCodes.Status200OK, null, status);
    }

    private bool ResetStaleDailyRemainingIfNeeded(ManagedPc pc)
    {
        var todayKey = _evaluator.CurrentLocalDateKey;
        if (string.Equals(pc.RemainingSecondsDateLocal, todayKey, StringComparison.Ordinal))
        {
            return false;
        }

        var changed = pc.RemainingSeconds != 0 ||
                      pc.GraceSecondsRemaining != null ||
                      pc.RemainingSecondsDateLocal != todayKey ||
                      pc.CurrentState == SessionState.ActiveApproved;

        pc.RemainingSeconds = 0;
        pc.GraceSecondsRemaining = null;
        pc.RemainingSecondsDateLocal = todayKey;
        if (pc.CurrentState == SessionState.ActiveApproved)
        {
            pc.CurrentState = SessionState.Idle;
        }

        return changed;
    }

    public async Task<OperationResult<List<ScheduleRuleDto>>> UpdateRulesAsync(
        string pcId,
        string adminName,
        UpdateScheduleRulesRequest request,
        CancellationToken ct = default)
    {
        var pc = await _db.ManagedPcs
            .Include(p => p.ScheduleRules)
            .FirstOrDefaultAsync(p => p.Id == pcId, ct);
        if (pc is null)
        {
            return new(false, StatusCodes.Status404NotFound, "PC bulunamadı.", null);
        }

        foreach (var dto in request.Rules)
        {
            var existing = pc.ScheduleRules.FirstOrDefault(r => r.DayOfWeek == dto.DayOfWeek);
            if (existing is null)
            {
                existing = new ScheduleRule { Id = Guid.NewGuid(), PcId = pcId, DayOfWeek = dto.DayOfWeek };
                _db.ScheduleRules.Add(existing);
            }

            existing.IsAllowed = dto.IsAllowed;
            existing.AllowedStartTime = TimeOnly.TryParse(dto.AllowedStartTime, out var s) ? s.ToString("HH:mm") : "09:00";
            existing.AllowedEndTime = TimeOnly.TryParse(dto.AllowedEndTime, out var e) ? e.ToString("HH:mm") : "22:00";
            existing.DailyLimitMinutes = Math.Clamp(dto.DailyLimitMinutes, 0, 1440);
            existing.RequireApprovalOnLogin = dto.RequireApprovalOnLogin;
        }

        await _db.SaveChangesAsync(ct);

        var updatedDtos = await _db.ScheduleRules
            .Where(r => r.PcId == pcId)
            .OrderBy(r => r.DayOfWeek)
            .Select(r => new ScheduleRuleDto(
                r.DayOfWeek,
                r.IsAllowed,
                r.AllowedStartTime,
                r.AllowedEndTime,
                r.DailyLimitMinutes,
                r.RequireApprovalOnLogin))
            .ToListAsync(ct);

        await _hub.Clients.Group(PcGroup(pcId)).SendAsync(HubEvents.RulesUpdated, updatedDtos, ct);
        await _hub.Clients.Group(AdminsGroup).SendAsync(HubEvents.RulesUpdated, updatedDtos, ct);
        await BroadcastPcStatusAsync(pcId, ct);

        await AddAuditAsync(pcId, ActorType.Admin, adminName, "Kurallar Güncellendi",
            $"{updatedDtos.Count} günlük kural tablosu güncellendi.", ct);

        return new(true, StatusCodes.Status200OK, null, updatedDtos);
    }

    public static AccessRequestDto ToDto(AccessRequest r) => new(
        r.Id,
        r.PcId,
        r.Type,
        r.Status,
        r.WindowsUserName,
        r.RequestedMinutes,
        r.ApprovedMinutes,
        r.UserNote,
        r.ResolvedByAdminId,
        r.ResolvedByAdminName,
        r.AdminNote,
        r.CreatedAtUtc,
        r.ResolvedAtUtc
    );

    public static AuditLogDto ToDto(AuditLog a) => new(
        a.Id,
        a.PcId,
        a.ActorType,
        a.ActorName,
        a.Action,
        a.Details,
        a.TimestampUtc
    );
}
