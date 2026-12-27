using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PcAccessControl.Backend.Data;
using Xunit;

namespace PcAccessControl.Backend.Tests;

public sealed class TestBackendFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestApiKey = "TEST_API_KEY_1234567890";
    public const string TestBootstrapInvite = "TEST-INVITE-01";
    public const string TestPcId = "ev-oyun-pc";
    public const string TestAgentSecret = "TEST_AGENT_SECRET_123";

    private readonly SqliteConnection _sqliteConnection = new("DataSource=:memory:");
    private readonly bool _enforceHmac;
    private readonly int _maxAdmins;

    public TestBackendFactory(bool enforceHmac = false, int maxAdmins = 2)
    {
        _enforceHmac = enforceHmac;
        _maxAdmins = maxAdmins;
        _sqliteConnection.Open();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _sqliteConnection.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["Security:ApiKey"] = TestApiKey,
                ["Security:JwtSigningKey"] = "TEST_JWT_SIGNING_KEY_WITH_MORE_THAN_32_BYTES_LENGTH!",
                ["Security:BootstrapInviteCode"] = TestBootstrapInvite,
                ["Security:MaxAdmins"] = _maxAdmins.ToString(),
                ["Security:EnforceHmacSignature"] = _enforceHmac ? "true" : "false",
                ["AgentBootstrap:DefaultPcId"] = TestPcId,
                ["AgentBootstrap:DefaultMachineName"] = "TEST-PC",
                ["AgentBootstrap:DefaultAgentSecret"] = TestAgentSecret,
                ["Apns:Enabled"] = "false"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.AddDbContext<AppDbContext>(opt => opt.UseSqlite(_sqliteConnection));
        });
    }
}
