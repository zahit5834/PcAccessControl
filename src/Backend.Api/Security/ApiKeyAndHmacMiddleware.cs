using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Options;
using PcAccessControl.Shared;

namespace PcAccessControl.Backend.Security;

public sealed class ApiKeyMiddleware
{
    private readonly RequestDelegate _next;
    private readonly SecurityOptions _security;

    public ApiKeyMiddleware(RequestDelegate next, IOptions<SecurityOptions> security)
    {
        _next = next;
        _security = security.Value;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (path.Equals("/health", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/swagger", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        string? providedKey = null;
        if (context.Request.Headers.TryGetValue("X-Api-Key", out var headerVal))
        {
            providedKey = headerVal.ToString();
        }
        else if (path.StartsWith(HubEvents.HubPath, StringComparison.OrdinalIgnoreCase) &&
                 context.Request.Query.TryGetValue("api_key", out var queryVal))
        {
            providedKey = queryVal.ToString();
        }

        if (string.IsNullOrWhiteSpace(providedKey) || !ConstantTimeEquals(providedKey, _security.ApiKey))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "Invalid or missing X-Api-Key." });
            return;
        }

        await _next(context);
    }

    private static bool ConstantTimeEquals(string a, string b)
    {
        var bytesA = Encoding.UTF8.GetBytes(a);
        var bytesB = Encoding.UTF8.GetBytes(b);
        return bytesA.Length == bytesB.Length && CryptographicOperations.FixedTimeEquals(bytesA, bytesB);
    }
}

public sealed class HmacSignatureMiddleware
{
    private readonly RequestDelegate _next;
    private readonly SecurityOptions _security;

    public HmacSignatureMiddleware(RequestDelegate next, IOptions<SecurityOptions> security)
    {
        _next = next;
        _security = security.Value;
    }

    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        // Public/bootstrap endpoints and SignalR WebSocket transport do not carry per-request HTTP body signatures.
        if (path.Equals("/health", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/swagger", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(HubEvents.HubPath, StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/auth/pair", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/auth/refresh", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/auth/agent/token", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        if (context.User.Identity?.IsAuthenticated != true)
        {
            await _next(context);
            return;
        }

        var hasSig = context.Request.Headers.TryGetValue("X-Signature", out var sigHeader);
        var hasTs = context.Request.Headers.TryGetValue("X-Timestamp", out var tsHeader);

        if (!hasSig && !_security.EnforceHmacSignature)
        {
            await _next(context);
            return;
        }

        if (!hasSig || !hasTs || !long.TryParse(tsHeader.ToString(), out var unixTs))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "Missing or invalid X-Signature / X-Timestamp headers." });
            return;
        }

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (Math.Abs(nowUnix - unixTs) > _security.TimestampToleranceSeconds)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "Request timestamp outside allowed window." });
            return;
        }

        var role = context.User.FindFirstValue(ClaimTypes.Role);
        var subject = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        string? secret = null;

        if (role == "Admin" && Guid.TryParse(subject, out var adminId))
        {
            secret = await db.AdminUsers
                .Where(a => a.Id == adminId && a.IsActive)
                .Select(a => a.SigningSecret)
                .FirstOrDefaultAsync(context.RequestAborted);
        }
        else if (role == "Agent" && !string.IsNullOrWhiteSpace(subject))
        {
            secret = await db.ManagedPcs
                .Where(p => p.Id == subject)
                .Select(p => p.SigningSecret)
                .FirstOrDefaultAsync(context.RequestAborted);
        }

        if (string.IsNullOrWhiteSpace(secret))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "Signing secret not found for principal." });
            return;
        }

        context.Request.EnableBuffering();
        byte[] bodyBytes;
        using (var ms = new MemoryStream())
        {
            await context.Request.Body.CopyToAsync(ms, context.RequestAborted);
            bodyBytes = ms.ToArray();
        }
        context.Request.Body.Position = 0;

        var pathAndQuery = context.Request.Path.Value + context.Request.QueryString.Value;
        var ok = HmacSigner.VerifySignatureHex(
            secret,
            context.Request.Method,
            pathAndQuery,
            unixTs,
            bodyBytes,
            sigHeader.ToString());

        if (!ok)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "HMAC signature mismatch." });
            return;
        }

        await _next(context);
    }
}
