using Microsoft.EntityFrameworkCore;

namespace PcAccessControl.Backend.Data;

public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<ManagedPc> ManagedPcs => Set<ManagedPc>();
    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();
    public DbSet<InviteCode> InviteCodes => Set<InviteCode>();
    public DbSet<ScheduleRule> ScheduleRules => Set<ScheduleRule>();
    public DbSet<AccessRequest> AccessRequests => Set<AccessRequest>();
    public DbSet<SessionUsageLog> SessionUsageLogs => Set<SessionUsageLog>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ManagedPc>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.MachineName).HasMaxLength(128).IsRequired();
            e.Property(x => x.AgentSecretHash).HasMaxLength(128).IsRequired();
            e.Property(x => x.SigningSecret).HasMaxLength(128).IsRequired();
            e.Property(x => x.ActiveWindowsUser).HasMaxLength(128);
            e.Property(x => x.RemainingSecondsDateLocal).HasMaxLength(16);
            e.Property(x => x.UnlimitedModeByAdminName).HasMaxLength(128);
        });

        modelBuilder.Entity<AdminUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.DisplayName).HasMaxLength(128).IsRequired();
            e.Property(x => x.DeviceIdentifier).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.DeviceIdentifier);
            e.Property(x => x.ApnsDeviceToken).HasMaxLength(256);
            e.Property(x => x.RefreshTokenHash).HasMaxLength(128).IsRequired();
            e.Property(x => x.PreviousRefreshTokenHash).HasMaxLength(128);
            e.Property(x => x.SigningSecret).HasMaxLength(128).IsRequired();
        });

        modelBuilder.Entity<InviteCode>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Label).HasMaxLength(128);
        });

        modelBuilder.Entity<ScheduleRule>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PcId).HasMaxLength(64).IsRequired();
            e.Property(x => x.AllowedStartTime).HasMaxLength(10).IsRequired();
            e.Property(x => x.AllowedEndTime).HasMaxLength(10).IsRequired();
            e.HasIndex(x => new { x.PcId, x.DayOfWeek }).IsUnique();
            e.HasOne(x => x.Pc)
                .WithMany(p => p.ScheduleRules)
                .HasForeignKey(x => x.PcId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccessRequest>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PcId).HasMaxLength(64).IsRequired();
            e.Property(x => x.WindowsUserName).HasMaxLength(128).IsRequired();
            e.Property(x => x.UserNote).HasMaxLength(500);
            e.Property(x => x.ResolvedByAdminName).HasMaxLength(128);
            e.Property(x => x.AdminNote).HasMaxLength(500);
            e.HasIndex(x => new { x.PcId, x.Status, x.CreatedAtUtc });
            e.HasOne(x => x.Pc)
                .WithMany(p => p.AccessRequests)
                .HasForeignKey(x => x.PcId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SessionUsageLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PcId).HasMaxLength(64).IsRequired();
            e.Property(x => x.DateLocal).HasMaxLength(16).IsRequired();
            e.Property(x => x.WindowsUserName).HasMaxLength(128).IsRequired();
            e.HasIndex(x => new { x.PcId, x.DateLocal, x.WindowsUserName }).IsUnique();
            e.HasOne(x => x.Pc)
                .WithMany(p => p.UsageLogs)
                .HasForeignKey(x => x.PcId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PcId).HasMaxLength(64).IsRequired();
            e.Property(x => x.ActorName).HasMaxLength(128).IsRequired();
            e.Property(x => x.Action).HasMaxLength(128).IsRequired();
            e.Property(x => x.Details).HasMaxLength(1000).IsRequired();
            e.HasIndex(x => new { x.PcId, x.TimestampUtc });
            e.HasOne(x => x.Pc)
                .WithMany(p => p.AuditLogs)
                .HasForeignKey(x => x.PcId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        if (Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true)
        {
            var converter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter();
            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var prop in entityType.GetProperties())
                {
                    if (prop.ClrType == typeof(DateTimeOffset) || prop.ClrType == typeof(DateTimeOffset?))
                    {
                        prop.SetValueConverter(converter);
                    }
                }
            }
        }
    }
}
