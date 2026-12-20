using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PcAccessControl.Backend.Options;

namespace PcAccessControl.Backend.Data;

public static class DbSeeder
{
    public static string HashSecret(string raw)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string GenerateRandomSecret(int bytesLength = 32)
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(bytesLength)).ToLowerInvariant();
    }

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var security = scope.ServiceProvider.GetRequiredService<IOptions<SecurityOptions>>().Value;
        var agentBootstrap = scope.ServiceProvider.GetRequiredService<IOptions<AgentBootstrapOptions>>().Value;

        if (db.Database.IsNpgsql())
        {
            await db.Database.MigrateAsync(ct);
        }
        else
        {
            await db.Database.EnsureCreatedAsync(ct);
        }

        var pc = await db.ManagedPcs.FirstOrDefaultAsync(p => p.Id == agentBootstrap.DefaultPcId, ct);
        if (pc is null)
        {
            pc = new ManagedPc
            {
                Id = agentBootstrap.DefaultPcId,
                MachineName = agentBootstrap.DefaultMachineName,
                AgentSecretHash = HashSecret(agentBootstrap.DefaultAgentSecret),
                SigningSecret = GenerateRandomSecret(),
                IsOnline = false,
                CurrentState = Shared.SessionState.Offline,
                RemainingSeconds = 0,
                UnlimitedMode = false,
                CreatedAtUtc = DateTimeOffset.UtcNow
            };
            db.ManagedPcs.Add(pc);
            await db.SaveChangesAsync(ct);
        }

        var existingDays = await db.ScheduleRules
            .Where(r => r.PcId == pc.Id)
            .Select(r => r.DayOfWeek)
            .ToListAsync(ct);

        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            if (existingDays.Contains(day))
            {
                continue;
            }

            var isWeekend = day is DayOfWeek.Saturday or DayOfWeek.Sunday;
            db.ScheduleRules.Add(new ScheduleRule
            {
                Id = Guid.NewGuid(),
                PcId = pc.Id,
                DayOfWeek = day,
                IsAllowed = isWeekend,
                AllowedStartTime = "09:00",
                AllowedEndTime = "22:00",
                DailyLimitMinutes = isWeekend ? 120 : 0,
                RequireApprovalOnLogin = true
            });
        }

        var hasAdmins = await db.AdminUsers.AnyAsync(a => a.IsActive, ct);
        var hasBootstrapInvite = await db.InviteCodes.AnyAsync(c => c.Code == security.BootstrapInviteCode, ct);
        if (!hasAdmins && !hasBootstrapInvite && !string.IsNullOrWhiteSpace(security.BootstrapInviteCode))
        {
            db.InviteCodes.Add(new InviteCode
            {
                Id = Guid.NewGuid(),
                Code = security.BootstrapInviteCode,
                Label = "İlk Kurulum Davet Kodu",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(30)
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
