using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Hubs;
using PcAccessControl.Backend.Services;
using PcAccessControl.Shared;

namespace PcAccessControl.Backend.Controllers;

[ApiController]
[Route("api/pc")]
[Authorize(Roles = "Admin")]
public sealed class PcController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ControlOrchestrator _orchestrator;
    private readonly IHubContext<ControlHub> _hub;

    public PcController(
        AppDbContext db,
        ControlOrchestrator orchestrator,
        IHubContext<ControlHub> hub)
    {
        _db = db;
        _orchestrator = orchestrator;
        _hub = hub;
    }

    [HttpGet]
    public async Task<ActionResult<List<PcStatusDto>>> GetAll(CancellationToken ct)
    {
        var pcIds = await _db.ManagedPcs.Select(p => p.Id).ToListAsync(ct);
        var list = new List<PcStatusDto>(pcIds.Count);
        foreach (var id in pcIds)
        {
            var status = await _orchestrator.BuildPcStatusAsync(id, ct);
            if (status is not null) list.Add(status);
        }
        return Ok(list);
    }

    [HttpGet("{pcId}/status")]
    public async Task<ActionResult<PcStatusDto>> GetStatus(string pcId, CancellationToken ct)
    {
        var status = await _orchestrator.BuildPcStatusAsync(pcId, ct);
        return status is null ? NotFound() : Ok(status);
    }

    [HttpPost("{pcId}/unlimited-mode")]
    public async Task<ActionResult<PcStatusDto>> SetUnlimitedMode(
        string pcId,
        [FromBody] SetUnlimitedModeRequest request,
        CancellationToken ct)
    {
        var adminName = User.Identity?.Name ?? "Admin";
        var res = await _orchestrator.SetUnlimitedModeAsync(pcId, adminName, request, ct);
        return res.Success ? Ok(res.Data) : StatusCode(res.StatusCode, new { error = res.Error });
    }

    [HttpPost("{pcId}/adjust-time")]
    public async Task<ActionResult<PcStatusDto>> AdjustTime(
        string pcId,
        [FromBody] AdjustTimeRequest request,
        CancellationToken ct)
    {
        var adminName = User.Identity?.Name ?? "Admin";
        var res = await _orchestrator.AdjustTimeAsync(pcId, adminName, request, ct);
        return res.Success ? Ok(res.Data) : StatusCode(res.StatusCode, new { error = res.Error });
    }

    [HttpPost("{pcId}/set-time")]
    public async Task<ActionResult<PcStatusDto>> SetRemainingTime(
        string pcId,
        [FromBody] SetRemainingTimeRequest request,
        CancellationToken ct)
    {
        var adminName = User.Identity?.Name ?? "Admin";
        var res = await _orchestrator.SetRemainingTimeAsync(pcId, adminName, request, ct);
        return res.Success ? Ok(res.Data) : StatusCode(res.StatusCode, new { error = res.Error });
    }

    [HttpPost("{pcId}/lock")]
    public async Task<IActionResult> ForceLock(
        string pcId,
        [FromBody] ForceActionRequest? request,
        CancellationToken ct)
    {
        var pc = await _db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == pcId, ct);
        if (pc is null) return NotFound();

        var adminName = User.Identity?.Name ?? "Admin";
        var reason = request?.Reason ?? $"Bilgisayar {adminName} tarafından kilitlendi.";

        pc.CurrentState = SessionState.Locked;
        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group(ControlOrchestrator.PcGroup(pcId))
            .SendAsync(HubEvents.ForceLock, reason, ct);

        await _orchestrator.AddAuditAsync(pcId, ActorType.Admin, adminName, "Uzaktan Kilitlendi", reason, ct);
        await _orchestrator.BroadcastPcStatusAsync(pcId, ct);
        return Ok(new { locked = true });
    }

    [HttpPost("{pcId}/shutdown")]
    public async Task<IActionResult> ForceShutdown(
        string pcId,
        [FromBody] ForceActionRequest? request,
        CancellationToken ct)
    {
        var pc = await _db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == pcId, ct);
        if (pc is null) return NotFound();

        var adminName = User.Identity?.Name ?? "Admin";
        var reason = request?.Reason ?? $"Bilgisayar {adminName} tarafından kapatılıyor.";

        pc.CurrentState = SessionState.ShuttingDown;
        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group(ControlOrchestrator.PcGroup(pcId))
            .SendAsync(HubEvents.ForceShutdown, reason, ct);

        await _orchestrator.AddAuditAsync(pcId, ActorType.Admin, adminName, "Uzaktan Kapatma Komutu", reason, ct);
        await _orchestrator.BroadcastPcStatusAsync(pcId, ct);
        return Ok(new { shuttingDown = true });
    }

    [HttpGet("{pcId}/rules")]
    public async Task<ActionResult<List<ScheduleRuleDto>>> GetRules(string pcId, CancellationToken ct)
    {
        var exists = await _db.ManagedPcs.AnyAsync(p => p.Id == pcId, ct);
        if (!exists) return NotFound();

        var rules = await _db.ScheduleRules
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

        return Ok(rules);
    }

    [HttpPut("{pcId}/rules")]
    public async Task<ActionResult<List<ScheduleRuleDto>>> UpdateRules(
        string pcId,
        [FromBody] UpdateScheduleRulesRequest request,
        CancellationToken ct)
    {
        var adminName = User.Identity?.Name ?? "Admin";
        var res = await _orchestrator.UpdateRulesAsync(pcId, adminName, request, ct);
        return res.Success ? Ok(res.Data) : StatusCode(res.StatusCode, new { error = res.Error });
    }
}
