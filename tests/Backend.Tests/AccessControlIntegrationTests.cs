using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using PcAccessControl.Shared;
using Xunit;

namespace PcAccessControl.Backend.Tests;

public sealed class AccessControlIntegrationTests
{
    [Fact]
    public async Task ApiKey_IsEnforced_OnProtectedEndpoints()
    {
        await using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        var noKey = await client.GetAsync("/api/pc");
        Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);

        using var wrongKeyReq = new HttpRequestMessage(HttpMethod.Get, "/api/pc");
        wrongKeyReq.Headers.Add("X-Api-Key", "WRONG_KEY");
        var wrongKey = await client.SendAsync(wrongKeyReq);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongKey.StatusCode);
    }

    [Fact]
    public async Task MultiAdmin_Pairing_MaxTwoAdmins_And_RefreshRotation()
    {
        await using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", TestBackendFactory.TestApiKey);

        // 1. Pair Admin 1 ("Ben")
        var pair1Resp = await client.PostAsJsonAsync("/api/auth/pair", new PairAdminRequest(
            TestBackendFactory.TestBootstrapInvite, "Ben", "iphone-ben-1"));
        Assert.Equal(HttpStatusCode.OK, pair1Resp.StatusCode);
        var admin1 = await pair1Resp.Content.ReadFromJsonAsync<PairAdminResponse>();
        Assert.NotNull(admin1);

        // 2. Refresh token rotation works for Admin 1
        var refreshResp = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(
            admin1!.RefreshToken, "iphone-ben-1"));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
        var refreshed = await refreshResp.Content.ReadFromJsonAsync<RefreshTokenResponse>();
        Assert.NotNull(refreshed);
        Assert.NotEqual(admin1.RefreshToken, refreshed!.RefreshToken);

        // 3. Admin 1 creates invite for Admin 2 ("Abim")
        using var invReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/invite");
        invReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken);
        invReq.Content = JsonContent.Create(new CreateInviteRequest("Abim Daveti", 30));
        var invResp = await client.SendAsync(invReq);
        Assert.Equal(HttpStatusCode.OK, invResp.StatusCode);
        var invite = await invResp.Content.ReadFromJsonAsync<CreateInviteResponse>();

        // 4. Pair Admin 2 ("Abim")
        var pair2Resp = await client.PostAsJsonAsync("/api/auth/pair", new PairAdminRequest(
            invite!.Code, "Abim", "iphone-abim-2"));
        Assert.Equal(HttpStatusCode.OK, pair2Resp.StatusCode);

        // 5. Admin 1 cannot create a 3rd invite when MaxAdmins=2 reached
        using var inv3Req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/invite");
        inv3Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken);
        inv3Req.Content = JsonContent.Create(new CreateInviteRequest("Üçüncü", 30));
        var inv3Resp = await client.SendAsync(inv3Req);
        Assert.Equal(HttpStatusCode.Conflict, inv3Resp.StatusCode);
    }

    [Fact]
    public async Task MultiAdmin_Pairing_SupportsFiveAdmins_And_ExposesMaxAdminsHeader()
    {
        await using var factory = new TestBackendFactory(maxAdmins: 5);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", TestBackendFactory.TestApiKey);

        // Pair Admin 1 using bootstrap invite
        var pair1Resp = await client.PostAsJsonAsync("/api/auth/pair", new PairAdminRequest(
            TestBackendFactory.TestBootstrapInvite, "Admin 1", "device-admin-1"));
        Assert.Equal(HttpStatusCode.OK, pair1Resp.StatusCode);
        var admin1 = await pair1Resp.Content.ReadFromJsonAsync<PairAdminResponse>();
        Assert.NotNull(admin1);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin1!.AccessToken);

        // Pair Admins 2..5 using invites created by Admin 1
        for (var i = 2; i <= 5; i++)
        {
            var invResp = await client.PostAsJsonAsync("/api/auth/invite", new CreateInviteRequest($"Admin {i} Daveti", 30));
            Assert.Equal(HttpStatusCode.OK, invResp.StatusCode);
            var invite = await invResp.Content.ReadFromJsonAsync<CreateInviteResponse>();
            Assert.NotNull(invite);

            var pairResp = await client.PostAsJsonAsync("/api/auth/pair", new PairAdminRequest(
                invite!.Code, $"Admin {i}", $"device-admin-{i}"));
            Assert.Equal(HttpStatusCode.OK, pairResp.StatusCode);
        }

        // Verify GET /api/auth/admins exposes X-Max-Admins=5 and returns 5 active admins
        var listResp = await client.GetAsync("/api/auth/admins");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        Assert.True(listResp.Headers.TryGetValues("X-Max-Admins", out var headerValues));
        Assert.Equal("5", headerValues!.Single());
        var admins = await listResp.Content.ReadFromJsonAsync<List<AdminSummaryDto>>();
        Assert.NotNull(admins);
        Assert.Equal(5, admins!.Count(a => a.IsActive));

        // 6th invite must be rejected with 409 Conflict
        var inv6Resp = await client.PostAsJsonAsync("/api/auth/invite", new CreateInviteRequest("Altıncı", 30));
        Assert.Equal(HttpStatusCode.Conflict, inv6Resp.StatusCode);
    }

    [Fact]
    public async Task HmacSignature_IsValidated_WhenEnforced()
    {
        await using var factory = new TestBackendFactory(enforceHmac: true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", TestBackendFactory.TestApiKey);

        var pairResp = await client.PostAsJsonAsync("/api/auth/pair", new PairAdminRequest(
            TestBackendFactory.TestBootstrapInvite, "Ben", "iphone-hmac"));
        var admin = await pairResp.Content.ReadFromJsonAsync<PairAdminResponse>();
        Assert.NotNull(admin);

        // Missing signature -> 401
        using var unsignedReq = new HttpRequestMessage(HttpMethod.Get, "/api/pc");
        unsignedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin!.AccessToken);
        var unsignedResp = await client.SendAsync(unsignedReq);
        Assert.Equal(HttpStatusCode.Unauthorized, unsignedResp.StatusCode);

        // Valid signature -> 200
        var pathAndQuery = "/api/pc";
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var sig = HmacSigner.ComputeSignatureHex(admin.SigningSecret, "GET", pathAndQuery, ts, null);

        using var signedReq = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        signedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin.AccessToken);
        signedReq.Headers.Add("X-Timestamp", ts.ToString());
        signedReq.Headers.Add("X-Signature", sig);
        var signedResp = await client.SendAsync(signedReq);
        Assert.Equal(HttpStatusCode.OK, signedResp.StatusCode);
    }

    [Fact]
    public async Task SignalR_LoginApproval_TimeExtensionModified_And_UnlimitedMode_Flow()
    {
        await using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", TestBackendFactory.TestApiKey);

        // Pair Admin 1 & Admin 2
        var a1 = await (await client.PostAsJsonAsync("/api/auth/pair",
            new PairAdminRequest(TestBackendFactory.TestBootstrapInvite, "Ben", "dev-1")))
            .Content.ReadFromJsonAsync<PairAdminResponse>();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", a1!.AccessToken);
        var inv = await (await client.PostAsJsonAsync("/api/auth/invite", new CreateInviteRequest()))
            .Content.ReadFromJsonAsync<CreateInviteResponse>();

        var a2 = await (await client.PostAsJsonAsync("/api/auth/pair",
            new PairAdminRequest(inv!.Code, "Abim", "dev-2")))
            .Content.ReadFromJsonAsync<PairAdminResponse>();

        // Authenticate Agent
        var agentAuth = await (await client.PostAsJsonAsync("/api/auth/agent/token",
            new AgentAuthRequest(TestBackendFactory.TestPcId, "TEST-PC", TestBackendFactory.TestAgentSecret)))
            .Content.ReadFromJsonAsync<AgentAuthResponse>();
        Assert.NotNull(agentAuth);

        // Open all days in schedule rules so login test doesn't depend on day of week
        var allOpenRules = Enum.GetValues<DayOfWeek>()
            .Select(d => new ScheduleRuleDto(d, true, "00:00", "23:59", 180, true))
            .ToList();
        var putRulesResp = await client.PutAsJsonAsync($"/api/pc/{TestBackendFactory.TestPcId}/rules",
            new UpdateScheduleRulesRequest(allOpenRules));
        Assert.Equal(HttpStatusCode.OK, putRulesResp.StatusCode);

        // Connect SignalR clients (Agent + Admin 1 + Admin 2) using factory.Server.CreateHandler()
        var admin1NewReqTcs = new TaskCompletionSource<AccessRequestDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var admin2ResolvedTcs = new TaskCompletionSource<AccessRequestDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var agentGrantTcs = new TaskCompletionSource<SessionGrantCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
        var agentAddTimeTcs = new TaskCompletionSource<SessionGrantCommand>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var agentHub = BuildHubConnection(factory, agentAuth!.AccessToken);
        agentHub.On<SessionGrantCommand>(HubEvents.GrantSession, cmd => agentGrantTcs.TrySetResult(cmd));
        agentHub.On<SessionGrantCommand>(HubEvents.AddTime, cmd => agentAddTimeTcs.TrySetResult(cmd));

        await using var admin1Hub = BuildHubConnection(factory, a1.AccessToken);
        admin1Hub.On<AccessRequestDto>(HubEvents.PendingRequestCreated, req => admin1NewReqTcs.TrySetResult(req));

        await using var admin2Hub = BuildHubConnection(factory, a2!.AccessToken);
        admin2Hub.On<AccessRequestDto>(HubEvents.RequestResolved, req => admin2ResolvedTcs.TrySetResult(req));

        await agentHub.StartAsync();
        await admin1Hub.StartAsync();
        await admin2Hub.StartAsync();

        // 1. Agent requests login approval -> Admin 1 receives live PendingRequestCreated
        var loginReq = await agentHub.InvokeAsync<AccessRequestDto?>(HubEvents.RequestLoginApproval,
            new LoginApprovalRequestDto(TestBackendFactory.TestPcId, "MainUser"));
        Assert.NotNull(loginReq);

        var pushedToAdmin1 = await admin1NewReqTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(loginReq!.Id, pushedToAdmin1.Id);

        // 2. Admin 1 approves login -> Agent receives GrantSession, Admin 2 receives RequestResolved
        var approveResp = await client.PostAsJsonAsync($"/api/requests/{loginReq.Id}/approve",
            new ApproveRequestDto(90, "İyi oyunlar"));
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);

        var agentGrant = await agentGrantTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(90, agentGrant.GrantedMinutes);
        Assert.Equal("Ben", agentGrant.ApprovedByAdminName);

        var admin2Notified = await admin2ResolvedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AccessRequestStatus.ApprovedModified, admin2Notified.Status);

        // 3. Admin 2 tries to approve the already resolved request -> 409 Conflict
        using var dupApprove = new HttpRequestMessage(HttpMethod.Post, $"/api/requests/{loginReq.Id}/approve");
        dupApprove.Headers.Authorization = new AuthenticationHeaderValue("Bearer", a2.AccessToken);
        dupApprove.Content = JsonContent.Create(new ApproveRequestDto(60, null));
        var dupResp = await client.SendAsync(dupApprove);
        Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);

        // 4. Agent requests 60 min extension; Admin 2 modifies to 15 min -> ApprovedModified & AddTime pushed
        var extReq = await agentHub.InvokeAsync<AccessRequestDto?>(HubEvents.RequestTimeExtension,
            new TimeExtensionRequestDto(TestBackendFactory.TestPcId, "MainUser", 60, "Maç bitmedi"));
        Assert.NotNull(extReq);

        using var modApprove = new HttpRequestMessage(HttpMethod.Post, $"/api/requests/{extReq!.Id}/approve");
        modApprove.Headers.Authorization = new AuthenticationHeaderValue("Bearer", a2.AccessToken);
        modApprove.Content = JsonContent.Create(new ApproveRequestDto(15, "Sadece 15 dk"));
        var modResp = await client.SendAsync(modApprove);
        Assert.Equal(HttpStatusCode.OK, modResp.StatusCode);
        var modDto = await modResp.Content.ReadFromJsonAsync<AccessRequestDto>();
        Assert.Equal(AccessRequestStatus.ApprovedModified, modDto!.Status);
        Assert.Equal(15, modDto.ApprovedMinutes);

        var agentAdd = await agentAddTimeTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(15, agentAdd.GrantedMinutes);
        Assert.True(agentAdd.IsTimeAddition);

        // 5. Toggle "Ben Oynuyorum (Süresiz Mod)" on -> check audit log records Admin name
        var unlimResp = await client.PostAsJsonAsync($"/api/pc/{TestBackendFactory.TestPcId}/unlimited-mode",
            new SetUnlimitedModeRequest(true, "Ben oynuyorum"));
        Assert.Equal(HttpStatusCode.OK, unlimResp.StatusCode);
        var status = await unlimResp.Content.ReadFromJsonAsync<PcStatusDto>();
        Assert.True(status!.UnlimitedMode);
        Assert.Equal("Ben", status.UnlimitedModeByAdminName);

        var logs = await client.GetFromJsonAsync<List<AuditLogDto>>($"/api/audit-logs?pcId={TestBackendFactory.TestPcId}");
        Assert.Contains(logs!, l => l.Action == "Ben Oynuyorum Modu Açıldı" && l.ActorName == "Ben");
    }

    [Fact]
    public async Task DisallowedDayRule_AutoBlocksLogin()
    {
        await using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", TestBackendFactory.TestApiKey);

        var a1 = await (await client.PostAsJsonAsync("/api/auth/pair",
            new PairAdminRequest(TestBackendFactory.TestBootstrapInvite, "Ben", "dev-rule")))
            .Content.ReadFromJsonAsync<PairAdminResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", a1!.AccessToken);

        var allClosedRules = Enum.GetValues<DayOfWeek>()
            .Select(d => new ScheduleRuleDto(d, false, "09:00", "22:00", 0, true))
            .ToList();
        await client.PutAsJsonAsync($"/api/pc/{TestBackendFactory.TestPcId}/rules",
            new UpdateScheduleRulesRequest(allClosedRules));

        var agentAuth = await (await client.PostAsJsonAsync("/api/auth/agent/token",
            new AgentAuthRequest(TestBackendFactory.TestPcId, "TEST-PC", TestBackendFactory.TestAgentSecret)))
            .Content.ReadFromJsonAsync<AgentAuthResponse>();

        await using var agentHub = BuildHubConnection(factory, agentAuth!.AccessToken);
        var denyTcs = new TaskCompletionSource<SessionDenyCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
        agentHub.On<SessionDenyCommand>(HubEvents.DenySession, cmd => denyTcs.TrySetResult(cmd));
        await agentHub.StartAsync();

        var res = await agentHub.InvokeAsync<AccessRequestDto?>(HubEvents.RequestLoginApproval,
            new LoginApprovalRequestDto(TestBackendFactory.TestPcId, "MainUser"));

        Assert.NotNull(res);
        Assert.Equal(AccessRequestStatus.AutoBlockedByRule, res!.Status);

        var denyCmd = await denyTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(denyCmd.SignOutUser);
    }

    [Fact]
    public async Task WebPanel_StaticFiles_AreServedWithoutApiKey_WhileApiStaysProtected()
    {
        await using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();

        foreach (var path in new[] { "/", "/js/hmac.js", "/js/signalr-client.js", "/manifest.json" })
        {
            var resp = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        var protectedApi = await client.GetAsync("/api/pc");
        Assert.Equal(HttpStatusCode.Unauthorized, protectedApi.StatusCode);
    }

    [Fact]
    public async Task ConcurrentRefresh_WithinGraceWindow_SucceedsWithoutInvalidatingDevice()
    {
        await using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", TestBackendFactory.TestApiKey);

        var pairResp = await client.PostAsJsonAsync("/api/auth/pair", new PairAdminRequest(
            TestBackendFactory.TestBootstrapInvite, "Ben", "iphone-race"));
        Assert.Equal(HttpStatusCode.OK, pairResp.StatusCode);
        var admin = await pairResp.Content.ReadFromJsonAsync<PairAdminResponse>();
        Assert.NotNull(admin);

        // First refresh rotates token
        var r1Resp = await client.PostAsJsonAsync("/api/auth/refresh",
            new RefreshTokenRequest(admin!.RefreshToken, "iphone-race"));
        Assert.Equal(HttpStatusCode.OK, r1Resp.StatusCode);

        // Second concurrent request arriving with the SAME previous refresh token succeeds within grace window
        var r2Resp = await client.PostAsJsonAsync("/api/auth/refresh",
            new RefreshTokenRequest(admin.RefreshToken, "iphone-race"));
        Assert.Equal(HttpStatusCode.OK, r2Resp.StatusCode);

        // Completely wrong token is still rejected
        var badResp = await client.PostAsJsonAsync("/api/auth/refresh",
            new RefreshTokenRequest("not-a-valid-token", "iphone-race"));
        Assert.Equal(HttpStatusCode.Unauthorized, badResp.StatusCode);
    }

    [Fact]
    public async Task SetRemainingTime_And_DailyRollover_ResetsYesterdaysRemainingTime()
    {
        await using var factory = new TestBackendFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", TestBackendFactory.TestApiKey);

        var pairResp = await client.PostAsJsonAsync("/api/auth/pair",
            new PairAdminRequest(TestBackendFactory.TestBootstrapInvite, "Ben", "dev-settime"));
        var admin = await pairResp.Content.ReadFromJsonAsync<PairAdminResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin!.AccessToken);

        var agentAuth = await (await client.PostAsJsonAsync("/api/auth/agent/token",
            new AgentAuthRequest(TestBackendFactory.TestPcId, "TEST-PC", TestBackendFactory.TestAgentSecret)))
            .Content.ReadFromJsonAsync<AgentAuthResponse>();

        await using var agentHub = BuildHubConnection(factory, agentAuth!.AccessToken);
        var setTimeTcs = new TaskCompletionSource<SetRemainingTimeCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
        agentHub.On<SetRemainingTimeCommand>(HubEvents.SetRemainingTime, cmd => setTimeTcs.TrySetResult(cmd));
        await agentHub.StartAsync();

        // 1. Manually set remaining time to 45 minutes
        var setResp = await client.PostAsJsonAsync($"/api/pc/{TestBackendFactory.TestPcId}/set-time",
            new SetRemainingTimeRequest(45, "Elle ayarlandı"));
        Assert.Equal(HttpStatusCode.OK, setResp.StatusCode);
        var status = await setResp.Content.ReadFromJsonAsync<PcStatusDto>();
        Assert.Equal(45 * 60, status!.RemainingSeconds);
        Assert.Equal(SessionState.ActiveApproved, status.CurrentState);

        var pushed = await setTimeTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(45, pushed.Minutes);
        Assert.Equal("Ben", pushed.ChangedByAdminName);

        // 2. Simulate yesterday's leftover quota in DB -> BuildPcStatus resets it to 0
        using (var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(factory.Services))
        {
            var db = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                .GetRequiredService<PcAccessControl.Backend.Data.AppDbContext>(scope.ServiceProvider);
            var pc = db.ManagedPcs.First(p => p.Id == TestBackendFactory.TestPcId);
            pc.RemainingSecondsDateLocal = "2020-01-01";
            pc.RemainingSeconds = 3600;
            pc.CurrentState = SessionState.ActiveApproved;
            await db.SaveChangesAsync();
        }

        var afterRollover = await client.GetFromJsonAsync<PcStatusDto>($"/api/pc/{TestBackendFactory.TestPcId}/status");
        Assert.Equal(0, afterRollover!.RemainingSeconds);
        Assert.NotEqual(SessionState.ActiveApproved, afterRollover.CurrentState);
    }

    private static HubConnection BuildHubConnection(TestBackendFactory factory, string jwt)
    {
        var baseUri = factory.Server.BaseAddress;
        return new HubConnectionBuilder()
            .WithUrl(new Uri(baseUri, HubEvents.HubPath), opts =>
            {
                opts.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                opts.Headers["X-Api-Key"] = TestBackendFactory.TestApiKey;
                opts.AccessTokenProvider = () => Task.FromResult<string?>(jwt);
            })
            .Build();
    }
}
