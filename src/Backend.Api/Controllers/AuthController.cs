using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Options;
using PcAccessControl.Backend.Security;
using PcAccessControl.Backend.Services;
using PcAccessControl.Shared;

namespace PcAccessControl.Backend.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly JwtTokenService _jwt;
    private readonly SecurityOptions _security;
    private readonly AgentBootstrapOptions _agentOptions;
    private readonly ControlOrchestrator _orchestrator;

    public AuthController(
        AppDbContext db,
        JwtTokenService jwt,
        IOptions<SecurityOptions> security,
        IOptions<AgentBootstrapOptions> agentOptions,
        ControlOrchestrator orchestrator)
    {
        _db = db;
        _jwt = jwt;
        _security = security.Value;
        _agentOptions = agentOptions.Value;
        _orchestrator = orchestrator;
    }

    [HttpPost("pair")]
    [AllowAnonymous]
    public async Task<ActionResult<PairAdminResponse>> PairAdmin([FromBody] PairAdminRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.InviteCode) ||
            string.IsNullOrWhiteSpace(request.DisplayName) ||
            string.IsNullOrWhiteSpace(request.DeviceIdentifier))
        {
            return BadRequest(new { error = "InviteCode, DisplayName ve DeviceIdentifier zorunludur." });
        }

        var codeNormalized = request.InviteCode.Trim();
        var invite = await _db.InviteCodes
            .FirstOrDefaultAsync(c => c.Code == codeNormalized && c.UsedAtUtc == null, ct);

        if (invite is null || invite.ExpiresAtUtc < DateTimeOffset.UtcNow)
        {
            return BadRequest(new { error = "Geçersiz veya süresi dolmuş davet kodu." });
        }

        var existingDevice = await _db.AdminUsers
            .FirstOrDefaultAsync(a => a.DeviceIdentifier == request.DeviceIdentifier.Trim() && a.IsActive, ct);

        var activeAdminCount = await _db.AdminUsers.CountAsync(a => a.IsActive, ct);
        if (existingDevice is null && _security.MaxAdmins > 0 && activeAdminCount >= _security.MaxAdmins)
        {
            return Conflict(new { error = $"Maksimum yönetici sayısına ({_security.MaxAdmins}) ulaşıldı." });
        }

        var rawRefreshToken = DbSeeder.GenerateRandomSecret(48);
        var signingSecret = DbSeeder.GenerateRandomSecret(32);

        AdminUser admin;
        if (existingDevice is not null)
        {
            admin = existingDevice;
            admin.DisplayName = request.DisplayName.Trim();
            admin.RefreshTokenHash = DbSeeder.HashSecret(rawRefreshToken);
            admin.RefreshTokenExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(_security.RefreshTokenDays);
            admin.PreviousRefreshTokenHash = null;
            admin.PreviousRefreshTokenGraceUntilUtc = null;
            admin.SigningSecret = signingSecret;
            admin.ApnsDeviceToken = string.IsNullOrWhiteSpace(request.ApnsDeviceToken) ? admin.ApnsDeviceToken : request.ApnsDeviceToken.Trim();
            admin.LastSeenAtUtc = DateTimeOffset.UtcNow;
        }
        else
        {
            admin = new AdminUser
            {
                Id = Guid.NewGuid(),
                DisplayName = request.DisplayName.Trim(),
                DeviceIdentifier = request.DeviceIdentifier.Trim(),
                ApnsDeviceToken = string.IsNullOrWhiteSpace(request.ApnsDeviceToken) ? null : request.ApnsDeviceToken.Trim(),
                RefreshTokenHash = DbSeeder.HashSecret(rawRefreshToken),
                RefreshTokenExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(_security.RefreshTokenDays),
                SigningSecret = signingSecret,
                IsActive = true,
                PairedAtUtc = DateTimeOffset.UtcNow,
                LastSeenAtUtc = DateTimeOffset.UtcNow
            };
            _db.AdminUsers.Add(admin);
        }

        invite.UsedAtUtc = DateTimeOffset.UtcNow;
        invite.UsedByAdminId = admin.Id;

        await _db.SaveChangesAsync(ct);

        var (jwt, expiresAt) = _jwt.GenerateAdminToken(admin);
        await _orchestrator.AddAuditAsync(_agentOptions.DefaultPcId, ActorType.Admin, admin.DisplayName,
            "Yönetici Cihaz Eşleştirildi", $"Cihaz: {admin.DeviceIdentifier}", ct);

        return Ok(new PairAdminResponse(
            admin.Id,
            admin.DisplayName,
            jwt,
            rawRefreshToken,
            signingSecret,
            expiresAt));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<ActionResult<RefreshTokenResponse>> RefreshToken([FromBody] RefreshTokenRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken) || string.IsNullOrWhiteSpace(request.DeviceIdentifier))
        {
            return BadRequest(new { error = "RefreshToken ve DeviceIdentifier zorunludur." });
        }

        var now = DateTimeOffset.UtcNow;
        var tokenHash = DbSeeder.HashSecret(request.RefreshToken.Trim());
        var deviceId = request.DeviceIdentifier.Trim();
        var admin = await _db.AdminUsers.FirstOrDefaultAsync(
            a => a.DeviceIdentifier == deviceId &&
                 a.IsActive &&
                 (a.RefreshTokenHash == tokenHash ||
                  (a.PreviousRefreshTokenHash == tokenHash &&
                   a.PreviousRefreshTokenGraceUntilUtc != null &&
                   a.PreviousRefreshTokenGraceUntilUtc >= now)),
            ct);

        if (admin is null || admin.RefreshTokenExpiresAtUtc < now)
        {
            return Unauthorized(new { error = "Geçersiz veya süresi dolmuş refresh token." });
        }

        // Keep previous token valid for 5 minutes to prevent concurrent refresh races or dropped responses.
        admin.PreviousRefreshTokenHash = admin.RefreshTokenHash;
        admin.PreviousRefreshTokenGraceUntilUtc = now.AddMinutes(5);

        var nextRefresh = DbSeeder.GenerateRandomSecret(48);
        admin.RefreshTokenHash = DbSeeder.HashSecret(nextRefresh);
        admin.RefreshTokenExpiresAtUtc = now.AddDays(_security.RefreshTokenDays);
        admin.LastSeenAtUtc = now;
        await _db.SaveChangesAsync(ct);

        var (jwt, expiresAt) = _jwt.GenerateAdminToken(admin);
        return Ok(new RefreshTokenResponse(admin.Id, admin.DisplayName, jwt, nextRefresh, expiresAt));
    }

    [HttpPost("invite")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<CreateInviteResponse>> CreateInvite([FromBody] CreateInviteRequest request, CancellationToken ct)
    {
        var activeCount = await _db.AdminUsers.CountAsync(a => a.IsActive, ct);
        if (_security.MaxAdmins > 0 && activeCount >= _security.MaxAdmins)
        {
            return Conflict(new { error = $"Zaten maksimum ({_security.MaxAdmins}) yönetici kayıtlı." });
        }

        var adminIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Guid.TryParse(adminIdStr, out var adminId);

        var code = GenerateShortInviteCode();
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(Math.Clamp(request.ExpiresInMinutes, 5, 10080));

        _db.InviteCodes.Add(new InviteCode
        {
            Id = Guid.NewGuid(),
            Code = code,
            Label = request.Label ?? "Yeni Yönetici Daveti",
            CreatedByAdminId = adminId == Guid.Empty ? null : adminId,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            ExpiresAtUtc = expiresAt
        });
        await _db.SaveChangesAsync(ct);

        return Ok(new CreateInviteResponse(code, expiresAt));
    }

    [HttpPost("apns-token")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateApnsToken([FromBody] UpdateApnsTokenRequest request, CancellationToken ct)
    {
        var adminIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(adminIdStr, out var adminId))
        {
            return Unauthorized();
        }

        var admin = await _db.AdminUsers.FirstOrDefaultAsync(a => a.Id == adminId && a.IsActive, ct);
        if (admin is null)
        {
            return NotFound();
        }

        admin.ApnsDeviceToken = request.ApnsDeviceToken.Trim();
        admin.LastSeenAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(new { updated = true });
    }

    [HttpGet("admins")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<List<AdminSummaryDto>>> GetAdmins(CancellationToken ct)
    {
        var admins = await _db.AdminUsers
            .OrderBy(a => a.PairedAtUtc)
            .Select(a => new AdminSummaryDto(
                a.Id,
                a.DisplayName,
                a.DeviceIdentifier,
                !string.IsNullOrWhiteSpace(a.ApnsDeviceToken),
                a.IsActive,
                a.PairedAtUtc,
                a.LastSeenAtUtc))
            .ToListAsync(ct);

        Response.Headers["X-Max-Admins"] = _security.MaxAdmins.ToString();
        return Ok(admins);
    }

    [HttpDelete("admins/{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> RevokeAdmin(Guid id, CancellationToken ct)
    {
        var currentAdminIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (Guid.TryParse(currentAdminIdStr, out var currentAdminId) && currentAdminId == id)
        {
            return BadRequest(new { error = "Aktif yönetici kendi cihazını silemez." });
        }

        var target = await _db.AdminUsers.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (target is null)
        {
            return NotFound();
        }

        target.IsActive = false;
        target.PreviousRefreshTokenHash = null;
        target.PreviousRefreshTokenGraceUntilUtc = null;
        await _db.SaveChangesAsync(ct);

        var actorName = User.Identity?.Name ?? "Admin";
        await _orchestrator.AddAuditAsync(_agentOptions.DefaultPcId, ActorType.Admin, actorName,
            "Yönetici Yetkisi Kaldırıldı", $"Kaldırılan cihaz: {target.DisplayName}", ct);

        return NoContent();
    }

    [HttpPost("agent/token")]
    [AllowAnonymous]
    public async Task<ActionResult<AgentAuthResponse>> AuthenticateAgent([FromBody] AgentAuthRequest request, CancellationToken ct)
    {
        var pc = await _db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == request.PcId, ct);
        if (pc is null)
        {
            return Unauthorized(new { error = "Bilinmeyen PcId." });
        }

        var providedHash = DbSeeder.HashSecret(request.AgentSecret);
        var hashA = Encoding.UTF8.GetBytes(providedHash);
        var hashB = Encoding.UTF8.GetBytes(pc.AgentSecretHash);
        if (hashA.Length != hashB.Length || !CryptographicOperations.FixedTimeEquals(hashA, hashB))
        {
            return Unauthorized(new { error = "Geçersiz AgentSecret." });
        }

        if (!string.IsNullOrWhiteSpace(request.MachineName))
        {
            pc.MachineName = request.MachineName.Trim();
            await _db.SaveChangesAsync(ct);
        }

        var (token, expiresAt) = _jwt.GenerateAgentToken(pc);
        return Ok(new AgentAuthResponse(pc.Id, token, pc.SigningSecret, expiresAt));
    }

    private static string GenerateShortInviteCode()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = RandomNumberGenerator.GetBytes(8);
        var sb = new StringBuilder(9);
        for (var i = 0; i < 8; i++)
        {
            if (i == 4) sb.Append('-');
            sb.Append(chars[bytes[i] % chars.Length]);
        }
        return sb.ToString();
    }
}
