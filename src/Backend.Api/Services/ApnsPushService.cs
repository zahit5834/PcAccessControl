using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Options;

namespace PcAccessControl.Backend.Services;

public interface IApnsPushService
{
    Task SendToAllAdminsAsync(
        string title,
        string body,
        string category,
        Dictionary<string, object?>? customData = null,
        CancellationToken ct = default);
}

public sealed class ApnsPushService : IApnsPushService, IDisposable
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ApnsOptions _options;
    private readonly ILogger<ApnsPushService> _logger;
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    private string? _cachedJwt;
    private DateTimeOffset _cachedJwtExpiresAt = DateTimeOffset.MinValue;

    public ApnsPushService(
        IServiceScopeFactory scopeFactory,
        IOptions<ApnsOptions> options,
        ILogger<ApnsPushService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;

        var handler = new SocketsHttpHandler
        {
            EnableMultipleHttp2Connections = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        };
        _httpClient = new HttpClient(handler)
        {
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher
        };
    }

    public async Task SendToAllAdminsAsync(
        string title,
        string body,
        string category,
        Dictionary<string, object?>? customData = null,
        CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            _logger.LogDebug("APNs disabled; skipping push '{Title}': {Body}", title, body);
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.TeamId) ||
            string.IsNullOrWhiteSpace(_options.KeyId) ||
            string.IsNullOrWhiteSpace(_options.BundleId))
        {
            _logger.LogWarning("APNs enabled but TeamId/KeyId/BundleId is incomplete.");
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var tokens = await db.AdminUsers
            .Where(a => a.IsActive && !string.IsNullOrWhiteSpace(a.ApnsDeviceToken))
            .Select(a => new { a.DisplayName, Token = a.ApnsDeviceToken! })
            .ToListAsync(ct);

        if (tokens.Count == 0)
        {
            _logger.LogInformation("No active APNs device tokens registered; skipping push '{Title}'.", title);
            return;
        }

        string? jwt;
        try
        {
            jwt = await GetOrCreateProviderJwtAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate APNs provider JWT.");
            return;
        }

        var host = _options.UseSandbox ? "https://api.sandbox.push.apple.com" : "https://api.push.apple.com";
        var payloadDict = new Dictionary<string, object?>
        {
            ["aps"] = new Dictionary<string, object?>
            {
                ["alert"] = new Dictionary<string, object?>
                {
                    ["title"] = title,
                    ["body"] = body
                },
                ["sound"] = "default",
                ["category"] = category,
                ["interruption-level"] = "time-sensitive"
            }
        };

        if (customData is not null)
        {
            foreach (var kv in customData)
            {
                payloadDict[kv.Key] = kv.Value;
            }
        }

        var json = JsonSerializer.Serialize(payloadDict);

        foreach (var target in tokens)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{host}/3/device/{target.Token}");
                req.Version = HttpVersion.Version20;
                req.Headers.Authorization = new AuthenticationHeaderValue("bearer", jwt);
                req.Headers.TryAddWithoutValidation("apns-topic", _options.BundleId);
                req.Headers.TryAddWithoutValidation("apns-push-type", "alert");
                req.Headers.TryAddWithoutValidation("apns-priority", "10");
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");

                using var resp = await _httpClient.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    var err = await resp.Content.ReadAsStringAsync(ct);
                    _logger.LogWarning("APNs push to {Admin} failed ({Status}): {Error}", target.DisplayName, resp.StatusCode, err);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception while sending APNs push to {Admin}", target.DisplayName);
            }
        }
    }

    private async Task<string> GetOrCreateProviderJwtAsync(CancellationToken ct)
    {
        if (_cachedJwt is not null && DateTimeOffset.UtcNow < _cachedJwtExpiresAt)
        {
            return _cachedJwt;
        }

        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_cachedJwt is not null && DateTimeOffset.UtcNow < _cachedJwtExpiresAt)
            {
                return _cachedJwt;
            }

            var pem = LoadPrivateKeyPem();
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(pem);

            var headerJson = JsonSerializer.Serialize(new { alg = "ES256", kid = _options.KeyId });
            var iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var payloadJson = JsonSerializer.Serialize(new { iss = _options.TeamId, iat });

            var headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
            var payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
            var unsigned = $"{headerB64}.{payloadB64}";

            var sig = ecdsa.SignData(Encoding.UTF8.GetBytes(unsigned), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            var sigB64 = Base64UrlEncode(sig);

            _cachedJwt = $"{unsigned}.{sigB64}";
            _cachedJwtExpiresAt = DateTimeOffset.UtcNow.AddMinutes(45);
            return _cachedJwt;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private string LoadPrivateKeyPem()
    {
        if (!string.IsNullOrWhiteSpace(_options.P8PrivateKeyBase64))
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(_options.P8PrivateKeyBase64));
        }

        if (!string.IsNullOrWhiteSpace(_options.P8PrivateKeyPath) && File.Exists(_options.P8PrivateKeyPath))
        {
            return File.ReadAllText(_options.P8PrivateKeyPath);
        }

        throw new InvalidOperationException("APNs .p8 private key is not configured.");
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        _tokenLock.Dispose();
    }
}
