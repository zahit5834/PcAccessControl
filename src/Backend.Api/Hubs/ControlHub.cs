using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Services;
using PcAccessControl.Shared;

namespace PcAccessControl.Backend.Hubs;

[Authorize]
public sealed class ControlHub : Hub
{
    private readonly AppDbContext _db;
    private readonly ControlOrchestrator _orchestrator;
    private readonly ILogger<ControlHub> _logger;

    public ControlHub(
        AppDbContext db,
        ControlOrchestrator orchestrator,
        ILogger<ControlHub> logger)
    {
        _db = db;
        _orchestrator = orchestrator;
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        var role = Context.User?.FindFirstValue(ClaimTypes.Role);
        var subject = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);

        if (role == "Admin")
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, ControlOrchestrator.AdminsGroup);
            if (Guid.TryParse(subject, out var adminId))
            {
                var admin = await _db.AdminUsers.FirstOrDefaultAsync(a => a.Id == adminId);
                if (admin is not null)
                {
                    admin.LastSeenAtUtc = DateTimeOffset.UtcNow;
                    await _db.SaveChangesAsync();
                }
            }
            _logger.LogInformation("Admin connected to SignalR: {Admin}", Context.User?.Identity?.Name);
        }
        else if (role == "Agent" && !string.IsNullOrWhiteSpace(subject))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, ControlOrchestrator.PcGroup(subject));
            var pc = await _db.ManagedPcs
                .Include(p => p.ScheduleRules)
                .FirstOrDefaultAsync(p => p.Id == subject);

            if (pc is not null)
            {
                pc.IsOnline = true;
                pc.LastHeartbeatAtUtc = DateTimeOffset.UtcNow;
                await _db.SaveChangesAsync();

                // Sync current rules & unlimited mode to connecting agent
                var rules = pc.ScheduleRules
                    .OrderBy(r => r.DayOfWeek)
                    .Select(r => new ScheduleRuleDto(
                        r.DayOfWeek, r.IsAllowed, r.AllowedStartTime, r.AllowedEndTime,
                        r.DailyLimitMinutes, r.RequireApprovalOnLogin))
                    .ToList();

                await Clients.Caller.SendAsync(HubEvents.RulesUpdated, rules);
                await Clients.Caller.SendAsync(HubEvents.SetUnlimitedMode,
                    new UnlimitedModeCommand(pc.UnlimitedMode, pc.UnlimitedModeByAdminName ?? "Sistem"));

                await _orchestrator.BroadcastPcStatusAsync(pc.Id);
            }

            _logger.LogInformation("PC Agent connected to SignalR: {PcId}", subject);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var role = Context.User?.FindFirstValue(ClaimTypes.Role);
        var subject = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);

        if (role == "Agent" && !string.IsNullOrWhiteSpace(subject))
        {
            var pc = await _db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == subject);
            if (pc is not null)
            {
                pc.IsOnline = false;
                pc.CurrentState = SessionState.Offline;
                await _db.SaveChangesAsync();
                await _orchestrator.BroadcastPcStatusAsync(pc.Id);
            }
            _logger.LogInformation("PC Agent disconnected from SignalR: {PcId}", subject);
        }

        await base.OnDisconnectedAsync(exception);
    }

    [Authorize(Roles = "Agent")]
    public async Task ReportAgentState(AgentHeartbeatDto heartbeat)
    {
        var pcId = Context.User?.FindFirstValue("pc_id") ?? heartbeat.PcId;
        await _orchestrator.HandleAgentHeartbeatAsync(heartbeat with { PcId = pcId });
    }

    [Authorize(Roles = "Agent")]
    public async Task<AccessRequestDto?> RequestLoginApproval(LoginApprovalRequestDto request)
    {
        var pcId = Context.User?.FindFirstValue("pc_id") ?? request.PcId;
        return await _orchestrator.HandleLoginApprovalRequestAsync(request with { PcId = pcId });
    }

    [Authorize(Roles = "Agent")]
    public async Task<AccessRequestDto?> RequestTimeExtension(TimeExtensionRequestDto request)
    {
        var pcId = Context.User?.FindFirstValue("pc_id") ?? request.PcId;
        return await _orchestrator.HandleTimeExtensionRequestAsync(request with { PcId = pcId });
    }

    [Authorize(Roles = "Agent")]
    public async Task NotifyShutdownInitiated(string windowsUserName, string reason)
    {
        var pcId = Context.User?.FindFirstValue("pc_id") ?? "ev-oyun-pc";
        await _orchestrator.AddAuditAsync(pcId, ActorType.System, windowsUserName, "Otomatik Kapatma", reason);
    }
}
