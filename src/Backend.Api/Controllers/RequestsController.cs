using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Services;
using PcAccessControl.Shared;

namespace PcAccessControl.Backend.Controllers;

[ApiController]
[Route("api/requests")]
[Authorize(Roles = "Admin")]
public sealed class RequestsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ControlOrchestrator _orchestrator;

    public RequestsController(AppDbContext db, ControlOrchestrator orchestrator)
    {
        _db = db;
        _orchestrator = orchestrator;
    }

    [HttpGet("pending")]
    public async Task<ActionResult<List<AccessRequestDto>>> GetPending([FromQuery] string? pcId, CancellationToken ct)
    {
        var query = _db.AccessRequests.Where(r => r.Status == AccessRequestStatus.Pending);
        if (!string.IsNullOrWhiteSpace(pcId))
        {
            query = query.Where(r => r.PcId == pcId);
        }

        var items = await query
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync(ct);

        return Ok(items.Select(ControlOrchestrator.ToDto).ToList());
    }

    [HttpGet("recent")]
    public async Task<ActionResult<List<AccessRequestDto>>> GetRecent(
        [FromQuery] string? pcId,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var query = _db.AccessRequests.AsQueryable();
        if (!string.IsNullOrWhiteSpace(pcId))
        {
            query = query.Where(r => r.PcId == pcId);
        }

        var items = await query
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(Math.Clamp(limit, 1, 200))
            .ToListAsync(ct);

        return Ok(items.Select(ControlOrchestrator.ToDto).ToList());
    }

    [HttpPost("{id:guid}/approve")]
    public async Task<ActionResult<AccessRequestDto>> Approve(
        Guid id,
        [FromBody] ApproveRequestDto? body,
        CancellationToken ct)
    {
        var adminIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Guid.TryParse(adminIdStr, out var adminId);
        var adminName = User.Identity?.Name ?? "Admin";

        var res = await _orchestrator.ApproveRequestAsync(id, adminId, adminName, body ?? new ApproveRequestDto(), ct);
        if (!res.Success)
        {
            return StatusCode(res.StatusCode, new { error = res.Error, request = res.Data });
        }
        return Ok(res.Data);
    }

    [HttpPost("{id:guid}/deny")]
    public async Task<ActionResult<AccessRequestDto>> Deny(
        Guid id,
        [FromBody] DenyRequestDto? body,
        CancellationToken ct)
    {
        var adminIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Guid.TryParse(adminIdStr, out var adminId);
        var adminName = User.Identity?.Name ?? "Admin";

        var res = await _orchestrator.DenyRequestAsync(id, adminId, adminName, body ?? new DenyRequestDto(), ct);
        if (!res.Success)
        {
            return StatusCode(res.StatusCode, new { error = res.Error, request = res.Data });
        }
        return Ok(res.Data);
    }
}
