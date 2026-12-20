using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PcAccessControl.Backend.Data;
using PcAccessControl.Backend.Options;

namespace PcAccessControl.Backend.Security;

public sealed class JwtTokenService
{
    private readonly SecurityOptions _options;

    public JwtTokenService(IOptions<SecurityOptions> options)
    {
        _options = options.Value;
    }

    public (string Token, DateTimeOffset ExpiresAtUtc) GenerateAdminToken(AdminUser admin)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, admin.Id.ToString()),
            new(ClaimTypes.NameIdentifier, admin.Id.ToString()),
            new(ClaimTypes.Name, admin.DisplayName),
            new(ClaimTypes.Role, "Admin"),
            new("device_id", admin.DeviceIdentifier)
        };

        return BuildToken(claims);
    }

    public (string Token, DateTimeOffset ExpiresAtUtc) GenerateAgentToken(ManagedPc pc)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, pc.Id),
            new(ClaimTypes.NameIdentifier, pc.Id),
            new(ClaimTypes.Name, pc.MachineName),
            new(ClaimTypes.Role, "Agent"),
            new("pc_id", pc.Id)
        };

        return BuildToken(claims);
    }

    private (string Token, DateTimeOffset ExpiresAtUtc) BuildToken(IEnumerable<Claim> claims)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.JwtSigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var expires = DateTimeOffset.UtcNow.AddMinutes(_options.AccessTokenMinutes);

        var token = new JwtSecurityToken(
            issuer: _options.JwtIssuer,
            audience: _options.JwtAudience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expires.UtcDateTime,
            signingCredentials: creds);

        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}
