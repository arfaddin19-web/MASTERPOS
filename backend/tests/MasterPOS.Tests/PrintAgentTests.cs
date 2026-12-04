using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using MasterPOS.Api.Printing;
using MasterPOS.Application.Printing;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Utility;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MasterPOS.Tests;

/// <summary>
/// The Phase 3 print-agent protocol server side
/// (docs/PRINT-AGENT-PROTOCOL.md §13.1).
///
/// SEEDING RULE (same hazard PrintQueueTenancyTests documents): the fixture
/// boots the real on-prem drainer on the OnPrem leg, and its FetchBatch is
/// tenant-blind — any row seeded as Pending would be flipped to Printing
/// within ~300 ms and break these tests randomly. Every queue seed here is
/// therefore born in a state the drainer never reads: `Leased` with a past
/// `LeasedUntilUtc`, which only the agent lease statement touches. The
/// Pending path itself is proven end-to-end on its own throwaway database
/// in PrintAgentFlowTests, where no drainer exists at all.
///
/// Mode-pinning: lease/ack tests boot a Cloud host (a default OnPrem host
/// is LocalQueue and must answer 409 — that fork has its own test).
/// </summary>
[Collection(ApiCollection.Name)]
public class PrintAgentTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _tag;
    private readonly string _marker;
    private readonly string _agentLabel;
    private readonly List<string> _deviceIds = [];

    public PrintAgentTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _marker = $"ZZpa{_tag}";
        _agentLabel = $"ZZ agent {_tag}";
    }

    // ------------------------------------------------------------- helpers

    private async Task<string> MintCodeAsync(Guid? branchId)
    {
        var response = await _fixture.AdminClient.PostJsonAsync(
            "/api/print/agent/enroll-codes",
            new { branchId, name = _agentLabel });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadAsAsync<MintResponse>();
        return body.Code;
    }

    /// <summary>Full exchange on the fixture host (enrollment is
    /// mode-independent — only the LEASE fork depends on PrintJobs:Mode).
    /// Returns the token together with the device id it was bound to, which
    /// the server deliberately does not echo (the agent sent it).</summary>
    private async Task<(EnrollResponse Agent, string DeviceId)> EnrollAsync(
        string code, string? deviceId = null)
    {
        deviceId ??= NewDeviceId();
        var response = await _fixture.Factory.CreateClient().PostJsonAsync(
            "/api/print/agent/enroll",
            new { code, deviceId, name = _agentLabel, version = "1.0.0" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadAsAsync<EnrollResponse>(), deviceId);
    }

    private string NewDeviceId()
    {
        var id = Guid.NewGuid().ToString();
        _deviceIds.Add(id);
        return id;
    }

    private static HttpClient AgentClient(
        WebApplicationFactory<Program> host, EnrollResponse agent, string deviceId, bool withHeader = true)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", agent.Token);
        if (withHeader)
            client.DefaultRequestHeaders.Add("X-Device-Id", deviceId);
        return client;
    }

    /// <summary>Seeds one queue row directly. All seeds are born `Leased`
    /// with either a past (reclaimable) or future (untouchable) expiry —
    /// never Pending, which the fixture's drainer would steal (class doc).</summary>
    private async Task<Guid> SeedAsync(
        Guid companyId, Guid? branchId, string printer, DateTime createdAtUtc,
        bool expiredLease, Guid? leasedBy = null)
    {
        var id = Guid.NewGuid();
        var until = expiredLease
            ? createdAtUtc.AddSeconds(-1)            // well in the past
            : DateTime.UtcNow.AddMinutes(10);         // a live lease nobody may touch
        var owner = leasedBy ?? Guid.NewGuid();
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        // ONE hole per value: EF substitutes holes as @pN parameters, so a
        // hole-to-hole "-" would be SQL SUBTRACTION (nvarchar - guid), and a
        // hole inside 'quotes' would embed the literal "@pN" text. Concat
        // in C#, pass a single parameter.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO PrintJobs
                (Id, CompanyId, BranchId, Printer, DocName, Text, Copies, Cut,
                 Status, ConsecutiveFailures, CreatedAtUtc, LeasedBy, LeasedUntilUtc)
            VALUES
                ({id}, {companyId}, {branchId}, {printer}, { $"ZZ doc {_tag}" },
                 { $"{_marker}-{id:N}" }, 1, 0, 'Leased', 0, {createdAtUtc}, {owner}, {until})
            """);
        return id;
    }

    private async Task<(string Status, Guid? LeasedBy, string? LastError, int Failures)> RowAsync(Guid id)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        // Background scope = no HttpContext = tenant filter off (the same
        // reason the drainer can see every company's rows).
        var job = await db.PrintJobs.SingleAsync(j => j.Id == id);
        return (job.Status.ToString(), job.LeasedBy, job.LastError, job.ConsecutiveFailures);
    }

    private static async Task<List<Guid>> PollAsync(HttpClient client, params string[] printers)
    {
        var response = await client.PostJsonAsync("/api/print/agent/jobs",
            new { waitSeconds = 0, printers, version = "1.0.0" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadAsAsync<PollResponse>();
        return body.Jobs.Select(j => j.Id).ToList();
    }

    // ------------------------------------------------------------ the tests

    [Fact]
    public async Task Enrollment_code_yields_an_agent_token_with_the_protocol_claims()
    {
        var code = await MintCodeAsync(_fixture.BranchId);
        // Grouped for typing: 4 x 5 Crockford chars (alphabet excludes I/L/O/U).
        Assert.Matches(@"^[0-9A-HJKMNP-TV-Z]{5}(-[0-9A-HJKMNP-TV-Z]{5}){3}$", code);

        var deviceId = NewDeviceId();
        var (agent, _) = await EnrollAsync(code, deviceId);

        // The token IS the scope: everything the lease statement filters on
        // must be minted here, server-side, from the code's company+branch —
        // never from anything the agent says later (protocol §4.2).
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(agent.Token);
        Assert.Equal("agent", jwt.Claims.Single(c => c.Type == "typ").Value);
        Assert.Equal("Agent", jwt.Claims.Single(c => c.Type == ClaimTypes.Role).Value);
        Assert.Equal(_fixture.CompanyId, Guid.Parse(jwt.Claims.Single(c => c.Type == "companyId").Value));
        Assert.Equal(_fixture.BranchId, Guid.Parse(jwt.Claims.Single(c => c.Type == "branchId").Value));
        Assert.Equal(deviceId, jwt.Claims.Single(c => c.Type == "deviceId").Value);
        Assert.Equal(agent.AgentId, Guid.Parse(jwt.Claims.Single(c => c.Type == "agentId").Value));

        // One-year expiry: revocation is the binding row (checked per
        // request), the token clock is only a backstop.
        var days = (jwt.ValidTo - DateTime.UtcNow).TotalDays;
        Assert.InRange(days, 360, 370);

        // The identity row landed in Settings → Terminals' table with the
        // agent marker, the right branch, and a heartbeat from enrollment.
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var binding = await db.DeviceBindings.SingleAsync(b => b.DeviceId == deviceId && !b.IsDeleted);
        Assert.StartsWith("Agent:", binding.TerminalName);
        Assert.Equal(_fixture.BranchId, binding.BranchId);
        Assert.NotNull(binding.LastSeenUtc);
        Assert.Equal("1.0.0", binding.AgentVersion);
    }

    [Fact]
    public async Task Invalid_enrollment_codes_all_fail_with_one_uniform_401()
    {
        var anonymous = _fixture.Factory.CreateClient();

        // Unknown code.
        var garbage = await anonymous.PostJsonAsync("/api/print/agent/enroll",
            new { code = $"ZZZZZ-ZZZZZ-ZZZZZ-ZZZZZ-ZZZZZ", deviceId = NewDeviceId(), name = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, garbage.StatusCode);
        var garbageBody = await garbage.Content.ReadAsStringAsync();

        // Consumed code: enroll once, then again with the SAME code.
        var code = await MintCodeAsync(_fixture.BranchId);
        var first = await anonymous.PostJsonAsync("/api/print/agent/enroll",
            new { code, deviceId = NewDeviceId(), name = "x" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var second = await anonymous.PostJsonAsync("/api/print/agent/enroll",
            new { code, deviceId = NewDeviceId(), name = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        var consumedBody = await second.Content.ReadAsStringAsync();

        // Expired code: the only still-unconsumed mint this test owns.
        var expiring = await MintCodeAsync(_fixture.BranchId);
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var row = await db.PrintAgentEnrollments
                .Where(e => e.Name == _agentLabel && e.ConsumedAtUtc == null)
                .OrderByDescending(e => e.CreatedAtUtc)
                .FirstAsync();
            row.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        var stale = await anonymous.PostJsonAsync("/api/print/agent/enroll",
            new { code = expiring, deviceId = NewDeviceId(), name = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        var expiredBody = await stale.Content.ReadAsStringAsync();

        // THE point (protocol §4.2): all three indistinguishable — otherwise
        // the response is an oracle for which codes exist.
        Assert.Equal(garbageBody, consumedBody);
        Assert.Equal(garbageBody, expiredBody);
        Assert.Contains("enrollment code", garbageBody, StringComparison.OrdinalIgnoreCase);

        // Missing fields are a client bug, not a credential failure → 400.
        var malformed = await anonymous.PostJsonAsync("/api/print/agent/enroll", new { });
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
    }

    [Fact]
    public async Task Agent_tokens_are_refused_on_user_endpoints_and_vice_versa()
    {
        var (agent, deviceId) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        using var host = _fixture.CreateModeHost("Cloud");

        // 1. Agent token on an ordinary endpoint → the GLOBAL guard (403),
        //    before any controller logic runs (protocol §4.3).
        var agentOnUserRoute = host.CreateClient();
        agentOnUserRoute.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", agent.Token);
        var guarded = await agentOnUserRoute.GetAsync("/api/print/printers");
        Assert.Equal(HttpStatusCode.Forbidden, guarded.StatusCode);
        Assert.Contains("Agent tokens", await guarded.Content.ReadAsStringAsync());

        // 2. User token on an agent endpoint → role gate (403).
        var userOnAgentRoute = host.CreateClient();
        userOnAgentRoute.DefaultRequestHeaders.Authorization =
            _fixture.AdminClient.DefaultRequestHeaders.Authorization;
        var forbidden = await userOnAgentRoute.PostJsonAsync("/api/print/agent/jobs",
            new { waitSeconds = 0, printers = Array.Empty<string>(), version = "x" });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // 3. Agent token but NO X-Device-Id header → 401 (the header is the
        //    device-identity convention; the token claim alone is not enough).
        var noHeader = AgentClient(host, agent, deviceId, withHeader: false);
        var missing = await noHeader.PostJsonAsync("/api/print/agent/jobs",
            new { waitSeconds = 0, printers = Array.Empty<string>(), version = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

        // 4. Header that does not match the token's deviceId → 401 (a split
        //    means someone is replaying a stolen token with their own id).
        var wrongHeader = host.CreateClient();
        wrongHeader.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", agent.Token);
        wrongHeader.DefaultRequestHeaders.Add("X-Device-Id", Guid.NewGuid().ToString());
        var split = await wrongHeader.PostJsonAsync("/api/print/agent/jobs",
            new { waitSeconds = 0, printers = Array.Empty<string>(), version = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, split.StatusCode);

        // 5. Anonymous mint → 401 (the code exchange itself is the only
        //    anonymous agent route).
        var noAuth = await host.CreateClient().PostJsonAsync("/api/print/agent/enroll-codes",
            new { branchId = (Guid?)null, name = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode);
    }

    [Fact]
    public async Task The_lease_returns_only_jobs_for_this_company_branch_and_printer()
    {
        var (agent, deviceId) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        using var host = _fixture.CreateModeHost("Cloud");
        var client = AgentClient(host, agent, deviceId);

        var otherCompany = Guid.NewGuid();
        var otherBranch = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var excludedCompany = await SeedAsync(otherCompany, null, "ZZ-A Printer", now.AddMinutes(-6), true);
        var excludedBranch = await SeedAsync(_fixture.CompanyId, otherBranch, "ZZ-A Printer", now.AddMinutes(-5), true);
        var excludedPrinter = await SeedAsync(_fixture.CompanyId, _fixture.BranchId, "ZZ-B Printer", now.AddMinutes(-4), true);
        var match = await SeedAsync(_fixture.CompanyId, _fixture.BranchId, "ZZ-A Printer", now.AddMinutes(-3), true);
        var matchNullBranch = await SeedAsync(_fixture.CompanyId, null, "ZZ-A Printer", now.AddMinutes(-2), true);
        var matchEmptyPrinter = await SeedAsync(_fixture.CompanyId, _fixture.BranchId, "", now.AddMinutes(-1), true);

        var leased = await PollAsync(client, "ZZ-A Printer");

        // Exactly the three eligible, oldest-first (protocol §7: company +
        // (branch OR NULL) + printer match; an empty printer goes to any
        // agent of the branch). The foreign rows must not even surface.
        Assert.Equal(new[] { match, matchNullBranch, matchEmptyPrinter }, leased);
        Assert.DoesNotContain(excludedCompany, leased);
        Assert.DoesNotContain(excludedBranch, leased);
        Assert.DoesNotContain(excludedPrinter, leased);

        // And the claim actually took them (owner stamped, status flipped).
        var (status, leasedBy, _, _) = await RowAsync(match);
        Assert.Equal("Leased", status);
        Assert.Equal(agent.AgentId, leasedBy);

        // Foreign rows are untouched — still on their original owner.
        var foreign = await RowAsync(excludedCompany);
        Assert.Equal("Leased", foreign.Status);
        Assert.NotEqual(agent.AgentId, foreign.LeasedBy);
    }

    [Fact]
    public async Task Two_agents_polling_one_job_cannot_both_lease_it()
    {
        var (agentA, deviceA) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        var (agentB, deviceB) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));

        // Boot the Cloud host BEFORE seeding anything. WebApplicationFactory
        // boots lazily on the first CreateClient(), and that boot runs
        // ResetInFlightAsync — which turns a Leased row with an expired lease
        // back into Pending (PrintJobService.ResetInFlightAsync), re-opening
        // exactly the window the class-level seeding rule closes: the
        // fixture's OnPrem drainer is tenant-blind and will take a Pending row
        // within ~300 ms, after which BOTH polls come back empty and the test
        // fails intermittently. Boot first, seed second, then the row stays
        // drainer-invisible until an agent claims it.
        using var host = _fixture.CreateModeHost("Cloud");
        _ = host.CreateClient();

        var seed = await SeedAsync(
            _fixture.CompanyId, _fixture.BranchId, "ZZ-A Printer", DateTime.UtcNow.AddMinutes(-1), true);

        var pollA = PollAsync(AgentClient(host, agentA, deviceA), "ZZ-A Printer");
        var pollB = PollAsync(AgentClient(host, agentB, deviceB), "ZZ-A Printer");
        await Task.WhenAll(pollA, pollB);

        // The UPDLOCK/READPAST lease plus the claim guard together mean the
        // ONE eligible row can only be handed out once (protocol §6.2) — the
        // losing poll comes back empty, never the same job twice.
        var all = pollA.Result.Concat(pollB.Result).ToList();
        Assert.Equal(new[] { seed }, all);
    }

    [Fact]
    public async Task An_expired_lease_is_reclaimed_and_a_live_one_is_not()
    {
        var (agent, deviceId) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        using var host = _fixture.CreateModeHost("Cloud");
        var client = AgentClient(host, agent, deviceId);

        var expiredOwner = Guid.NewGuid();
        var expired = await SeedAsync(
            _fixture.CompanyId, _fixture.BranchId, "ZZ-A Printer",
            DateTime.UtcNow.AddMinutes(-5), true, leasedBy: expiredOwner);
        var liveOwner = Guid.NewGuid();
        var live = await SeedAsync(
            _fixture.CompanyId, _fixture.BranchId, "ZZ-A Printer",
            DateTime.UtcNow.AddMinutes(-4), false, leasedBy: liveOwner);

        var leased = await PollAsync(client, "ZZ-A Printer");

        Assert.Equal(new[] { expired }, leased);
        var (_, liveLeasedBy, _, _) = await RowAsync(live);
        Assert.Equal(liveOwner, liveLeasedBy); // a live holder's job is sacred
    }

    [Fact]
    public async Task Acknowledgements_record_outcomes_and_respect_lease_ownership()
    {
        var (agentA, deviceA) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        var (agentB, deviceB) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        using var host = _fixture.CreateModeHost("Cloud");
        var clientA = AgentClient(host, agentA, deviceA);
        var clientB = AgentClient(host, agentB, deviceB);

        var seed = await SeedAsync(
            _fixture.CompanyId, _fixture.BranchId, "ZZ-A Printer", DateTime.UtcNow.AddMinutes(-2), true);
        Assert.Equal(new[] { seed }, await PollAsync(clientA, "ZZ-A Printer"));

        // Another agent cannot resolve someone else's lease → 409.
        var stolen = await clientB.PostJsonAsync($"/api/print/agent/jobs/{seed}/ack",
            new { outcome = "Success" });
        Assert.Equal(HttpStatusCode.Conflict, stolen.StatusCode);

        // Unknown outcome is a client bug → 400.
        var bogus = await clientA.PostJsonAsync($"/api/print/agent/jobs/{seed}/ack",
            new { outcome = "Maybe" });
        Assert.Equal(HttpStatusCode.BadRequest, bogus.StatusCode);

        // Failed records the error and bumps the streak (same column the
        // on-prem drainer maintains).
        var failed = await clientA.PostJsonAsync($"/api/print/agent/jobs/{seed}/ack",
            new { outcome = "Failed", error = "paper out" });
        Assert.Equal(HttpStatusCode.OK, failed.StatusCode);
        var (status, _, lastError, failures) = await RowAsync(seed);
        Assert.Equal("Failed", status);
        Assert.Equal("paper out", lastError);
        Assert.Equal(1, failures);

        // The owner's retry is idempotent (the agent re-acks until one
        // lands) — the streak must NOT double-count.
        var retry = await clientA.PostJsonAsync($"/api/print/agent/jobs/{seed}/ack",
            new { outcome = "Failed", error = "paper out" });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var (_, _, _, failuresAgain) = await RowAsync(seed);
        Assert.Equal(1, failuresAgain);

        // A terminal job is never handed out again.
        Assert.Empty(await PollAsync(clientA, "ZZ-A Printer"));

        // Unknown job → 404.
        var missing = await clientA.PostJsonAsync($"/api/print/agent/jobs/{Guid.NewGuid()}/ack",
            new { outcome = "Success" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        // The happy path: Success clears the streak and stamps completion.
        var second = await SeedAsync(
            _fixture.CompanyId, _fixture.BranchId, "ZZ-A Printer", DateTime.UtcNow.AddMinutes(-1), true);
        Assert.Equal(new[] { second }, await PollAsync(clientA, "ZZ-A Printer"));
        var ok = await clientA.PostJsonAsync($"/api/print/agent/jobs/{second}/ack",
            new { outcome = "Success" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var (okStatus, okBy, okError, okFailures) = await RowAsync(second);
        Assert.Equal("Success", okStatus);
        Assert.Equal(agentA.AgentId, okBy);
        Assert.Null(okError);
        Assert.Equal(0, okFailures);

        // Idempotent success re-ack from the owner; foreign re-ack still 409.
        var reOk = await clientA.PostJsonAsync($"/api/print/agent/jobs/{second}/ack",
            new { outcome = "Success" });
        Assert.Equal(HttpStatusCode.OK, reOk.StatusCode);
        var foreignReAck = await clientB.PostJsonAsync($"/api/print/agent/jobs/{second}/ack",
            new { outcome = "Success" });
        Assert.Equal(HttpStatusCode.Conflict, foreignReAck.StatusCode);
    }

    [Fact]
    public async Task A_released_agent_device_is_rejected_on_its_next_poll()
    {
        var (agent, deviceId) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        using var host = _fixture.CreateModeHost("Cloud");
        var client = AgentClient(host, agent, deviceId);

        // Alive: an empty-but-legal poll.
        Assert.Empty(await PollAsync(client, "ZZ-A Printer"));

        // Settings → Terminals release (soft delete) = the kill switch.
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var binding = await db.DeviceBindings.SingleAsync(b => b.DeviceId == deviceId && !b.IsDeleted);
            binding.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        var response = await client.PostJsonAsync("/api/print/agent/jobs",
            new { waitSeconds = 0, printers = Array.Empty<string>(), version = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("revoked", await response.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);

        // The kill switch is immediate on ack too — no state change allowed.
        var ack = await client.PostJsonAsync($"/api/print/agent/jobs/{Guid.NewGuid()}/ack",
            new { outcome = "Success" });
        Assert.Equal(HttpStatusCode.Unauthorized, ack.StatusCode);
    }

    [Fact]
    public async Task Status_lists_only_live_agents_with_a_freshness_flag()
    {
        // A plain counter device must never surface in the agent registry —
        // the "Agent: " TerminalName marker is what separates the two
        // populations (protocol §4.1).
        var posDevice = NewDeviceId();
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            db.DeviceBindings.Add(new Domain.Masters.DeviceBinding
            {
                CompanyId = _fixture.CompanyId,
                BranchId = _fixture.BranchId,
                DeviceId = posDevice,
                TerminalName = "Counter 1",
            });
            await db.SaveChangesAsync();
        }

        var (agent, deviceId) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        using var host = _fixture.CreateModeHost("Cloud");

        // Admin sees it: enrollment stamps the heartbeat, so Online=true and
        // the reported build is the one the agent sent.
        var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Authorization =
            _fixture.AdminClient.DefaultRequestHeaders.Authorization;
        var response = await admin.GetAsync("/api/print/agent/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadAsAsync<StatusResponse>();
        var row = Assert.Single(body.Agents);
        Assert.Equal(deviceId, row.DeviceId);
        Assert.Equal(_fixture.BranchId, row.BranchId);
        Assert.Equal("1.0.0", row.AgentVersion);
        Assert.True(row.Online, "a just-enrolled agent's heartbeat is fresh");
        Assert.StartsWith("Agent:", row.TerminalName);

        // The agent's OWN token is refused here: status is an admin view,
        // and this endpoint is not marked [AllowAgentToken] (protocol §4.3).
        var agentSelf = AgentClient(host, agent, deviceId);
        var selfRead = await agentSelf.GetAsync("/api/print/agent/status");
        Assert.Equal(HttpStatusCode.Forbidden, selfRead.StatusCode);

        // Anonymous is challenged, not leaked.
        var anon = await host.CreateClient().GetAsync("/api/print/agent/status");
        Assert.Equal(HttpStatusCode.Unauthorized, anon.StatusCode);

        // Revocation removes it from the registry (the binding is the row).
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var binding = await db.DeviceBindings.SingleAsync(b => b.DeviceId == deviceId && !b.IsDeleted);
            binding.IsDeleted = true;
            await db.SaveChangesAsync();
        }
        var afterResponse = await admin.GetAsync("/api/print/agent/status");
        var after = await afterResponse.ReadAsAsync<StatusResponse>();
        Assert.Empty(after.Agents);
    }

    [Fact]
    public async Task A_localqueue_install_refuses_agent_leases_with_409()
    {
        var (agent, deviceId) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        // Default OnPrem host = PrintJobs:Mode unset = LocalQueue.
        using var host = _fixture.CreateModeHost("OnPrem");
        var client = AgentClient(host, agent, deviceId);

        var response = await client.PostJsonAsync("/api/print/agent/jobs",
            new { waitSeconds = 0, printers = Array.Empty<string>(), version = "x" });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("LocalQueue", await response.Content.ReadAsStringAsync());

        // The invariant behind the 409: this install has its local drainer —
        // so an agent must never be able to pull the same rows.
        var hosted = host.Services.GetServices<IHostedService>();
        Assert.Contains(hosted, s => s is BackgroundPrintService);
    }

    [Fact]
    public async Task CloudRelay_on_prem_serves_leases_without_the_drainer()
    {
        var (agent, deviceId) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        // The OnPrem OPT-IN path (protocol §8): printers on a different box
        // than the API — same machine, explicit CloudRelay.
        using var host = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder
                .UseSetting("Deployment:Mode", "OnPrem")
                .UseSetting("PrintJobs:Mode", "CloudRelay")
                .UseSetting("ConnectionStrings:Default", ApiTestFixture.ConnectionString)
                .UseSetting("License:PublicKey", string.Empty)
                .UseSetting("Logging:EventLog:LogLevel:Default", "None"));

        var hosted = host.Services.GetServices<IHostedService>();
        Assert.DoesNotContain(hosted, s => s is BackgroundPrintService);
        Assert.Contains(hosted, s => s is PrintQueueRecoveryService);
        Assert.Contains(hosted, s => s is PrintJobRetentionService);

        var seed = await SeedAsync(
            _fixture.CompanyId, _fixture.BranchId, "ZZ-A Printer", DateTime.UtcNow.AddMinutes(-1), true);
        var leased = await PollAsync(AgentClient(host, agent, deviceId), "ZZ-A Printer");
        Assert.Equal(new[] { seed }, leased);
    }

    [Fact]
    public void PrintQueue_mode_resolution_follows_the_protocol_rules()
    {
        // Defaults: OnPrem keeps today's behaviour, Cloud can never drain.
        Assert.Equal("LocalQueue", PrintQueueMode.Resolve(null, "OnPrem").Value);
        Assert.Equal("CloudRelay", PrintQueueMode.Resolve(null, "Cloud").Value);
        // Deployment:Mode=Cloud outranks a wrong explicit value — a cloud
        // process must never winspool, whatever the file says.
        Assert.Equal("CloudRelay", PrintQueueMode.Resolve("LocalQueue", "Cloud").Value);
        Assert.Equal("CloudRelay", PrintQueueMode.Resolve("CloudRelay", "OnPrem").Value);
        // A typo must stop the boot, not silently change who drains.
        Assert.Throws<InvalidOperationException>(() => PrintQueueMode.Resolve("Bogus", "OnPrem"));
    }

    [Fact]
    public async Task Enqueue_stamps_the_branch_from_the_printers_master()
    {
        using var host = _fixture.CreateModeHost("Cloud");
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            _fixture.AdminClient.DefaultRequestHeaders.Authorization;

        var connectionInfo = $"ZZ Printer {_tag}";
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            db.Printers.Add(new Printer
            {
                Id = Guid.NewGuid(),
                CompanyId = _fixture.CompanyId,
                BranchId = _fixture.BranchId,
                Name = $"ZZ label {_tag}",
                PrinterType = PrinterType.Receipt,
                ConnectionInfo = connectionInfo,
                IsEnabled = true,
            });
            await db.SaveChangesAsync();
        }

        // The frontend enqueues Printer.ConnectionInfo (resolveWindowsPrinter),
        // so that master row's branch becomes the job's routing branch.
        var known = await client.PostJsonAsync("/api/print",
            new { printer = connectionInfo, text = $"{_marker}-known" });
        Assert.Equal(HttpStatusCode.OK, known.StatusCode);

        // A name no master row claims stays branch-agnostic (NULL) rather
        // than being guessed from ambient context (protocol §7.2).
        var unknown = await client.PostJsonAsync("/api/print",
            new { printer = $"ZZ Ghost {_tag}", text = $"{_marker}-unknown" });
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var knownJob = await db.PrintJobs.SingleAsync(j => j.Text == $"{_marker}-known");
            Assert.Equal(_fixture.BranchId, knownJob.BranchId);
            var unknownJob = await db.PrintJobs.SingleAsync(j => j.Text == $"{_marker}-unknown");
            Assert.Null(unknownJob.BranchId);
        }
    }

    [Fact]
    public async Task An_empty_hold_returns_promptly_without_hanging()
    {
        var (agent, deviceId) = await EnrollAsync(await MintCodeAsync(_fixture.BranchId));
        using var host = _fixture.CreateModeHost("Cloud");
        var client = AgentClient(host, agent, deviceId);

        var stopwatch = Stopwatch.StartNew();
        var response = await client.PostJsonAsync("/api/print/agent/jobs",
            new { waitSeconds = 1, printers = Array.Empty<string>(), version = "x" });
        stopwatch.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadAsAsync<PollResponse>();
        Assert.Empty(body.Jobs);
        // The hold is real (≥ the requested second) and bounded (returns —
        // a proxy cutting it short is also fine, the agent just re-polls).
        Assert.True(stopwatch.ElapsedMilliseconds >= 900,
            $"poll returned after only {stopwatch.ElapsedMilliseconds} ms — the hold did not run");
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10),
            $"poll took {stopwatch.Elapsed} — it hung past its hold");
    }

    // ------------------------------------------------------------- cleanup

    public void Dispose()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();

        // Queue seeds + enqueued slips: every text this class wrote starts
        // with the run-unique marker (seeds: {marker}-{guid}, enqueue tests:
        // {marker}-known/-unknown). No FKs on PrintJobs — a plain DELETE.
        db.Database.ExecuteSqlInterpolated(
            $"DELETE FROM PrintJobs WHERE Text LIKE {_marker + '%'}");

        // The identity rows this class enrolled (children of nothing the
        // fixture owns — safe to remove directly).
        foreach (var deviceId in _deviceIds)
            db.Database.ExecuteSqlInterpolated(
                $"DELETE FROM Masters.DeviceBindings WHERE DeviceId = {deviceId}");

        // The codes (consumed or not) and the printer master row. The schema
        // name Print is bracketed: PRINT is a T-SQL keyword and an unquoted
        // "Print." there parses as the start of a PRINT statement.
        db.Database.ExecuteSqlInterpolated(
            $"DELETE FROM [Print].[PrintAgentEnrollments] WHERE Name = {_agentLabel}");
        db.Database.ExecuteSqlInterpolated(
            $"DELETE FROM Utility.Printers WHERE Name = {($"ZZ label {_tag}")}");
    }

    // --------------------------------------------------------------- DTOs

    private sealed record MintResponse(string Code, DateTime ExpiresAtUtc, Guid BranchId, string Name);

    private sealed record EnrollResponse(
        string Token, DateTime ExpiresAtUtc, Guid AgentId, Guid CompanyId, Guid BranchId);

    private sealed record PollResponse(List<AgentJob> Jobs);

    private sealed record StatusResponse(List<AgentRow> Agents);

    private sealed record AgentRow(
        Guid AgentId, string DeviceId, string TerminalName, Guid BranchId,
        DateTime? LastSeenUtc, string? AgentVersion, bool Online);

    private sealed record AgentJob(
        Guid Id, string Printer, string DocName, string Text, string? QrPayload,
        int Copies, bool Cut, DateTime CreatedAtUtc, DateTime LeaseExpiresAtUtc);
}
