using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Services;
using PcAccessControl.Shared;

namespace PcAccessControl.Backend.Controllers;

[ApiController]
[Route("api/audit-logs")]
[Authorize(Roles = "Admin")]
public sealed class AuditLogsController : ControllerBase
{
    private readonly AppDbContext _db;

    public AuditLogsController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<ActionResult<List<AuditLogDto>>> GetLogs(
        [FromQuery] string? pcId,
        [FromQuery] int limit = 100,
        CancellationToken ct = default)
    {
        var query = _db.AuditLogs.AsQueryable();
        if (!string.IsNullOrWhiteSpace(pcId))
        {
            query = query.Where(l => l.PcId == pcId);
        }

        var items = await query
            .OrderByDescending(l => l.TimestampUtc)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(ct);

        return Ok(items.Select(ControlOrchestrator.ToDto).ToList());
    }
}
