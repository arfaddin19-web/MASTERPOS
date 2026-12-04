using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Setup;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Printing;
using MasterPOS.Domain.Utility;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// The roadmap's Phase 3 QA core, automated: **order → queue → agent lease →
/// ack** (PRINT-AGENT-PROTOCOL §13), on its own throwaway database.
///
/// Why a fresh DB: every other agent test seeds rows as expired-Leased
/// because the shared fixture DB has the on-prem drainer running on the
/// OnPrem leg (it would steal Pending rows within ~300 ms). Here there is no
/// drainer at all — the host is Cloud/CloudRelay and the fixture's drainer
/// lives in a different database — so the FULL chain can start from a real
/// `POST /api/print` Pending row. That is what proves the lease statement's
/// 'Pending' branch end-to-end (the shared tests only prove the
/// expired-Leased reclaim branch of the same WHERE).
/// </summary>
[Collection(ApiCollection.Name)]
public class PrintAgentFlowTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _dbName;
    private readonly string _tag;

    public PrintAgentFlowTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _dbName = $"MasterPOSTests_PAgent_{_tag}";
    }

    /// <summary>Same server as the fixture, different (fresh) database —
    /// Pooling=false so no pooled connection survives to block the DROP in
    /// Dispose (same trick as CloudSetupSlugTests).</summary>
    private string FreshConnectionString()
    {
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            ApiTestFixture.ConnectionString)
        {
            InitialCatalog = _dbName,
            Pooling = false,
        };
        return builder.ConnectionString;
    }

    [Fact]
    public async Task Order_to_queue_to_agent_lease_to_ack_round_trip()
    {
        var connectionString = FreshConnectionString();

        // Schema BEFORE the host boots (the recovery/retention hosted
        // services query on startup — same reason as ApiTestFixture).
        var schemaOptions = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        using (var schemaDb = new MasterPosDbContext(schemaOptions))
        {
            await ApiTestFixture.EnsureSchemaAsync(schemaDb);
        }

        using var host = _fixture.CreateModeHost("Cloud", connectionString);
        var client = host.CreateClient();

        // ---- the shop exists (first-run wizard, no org code sent) ----
        var username = $"zz-flow-{_tag}";
        var setupResponse = await client.PostJsonAsync("/api/setup", new SetupCompanyRequest(
            CompanyName: $"ZZ Agent Flow {_tag}",
            RegisteredName: null,
            BusinessType: "Cafe",
            PanNumber: null,
            TaxRegistrationType: "Vat",
            VatRegistrationNumber: null,
            VatRatePercent: 13,
            PayrollEnabled: false,
            TdsEnabled: true,
            BillingEnabled: true,
            BillPrintingEnabled: true,
            BranchName: "Main Branch",
            City: null,
            Address: null,
            Phone: null,
            PaymentModes: null,
            Printers: null,
            AdminFullName: "Flow Owner",
            AdminUsername: username,
            AdminPassword: "FlowPass!123",
            AdminEmail: null));
        Assert.Equal(HttpStatusCode.OK, setupResponse.StatusCode);
        var setup = await setupResponse.ReadAsAsync<SetupCompanyResponse>();

        var login = await client.PostJsonAsync("/api/auth/login", new
        {
            org = setup.Slug,
            username,
            password = "FlowPass!123",
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await login.ReadAsAsync<LoginResponse>();

        var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session.AccessToken);

        // The company's one and only branch — the code's scope target.
        Guid branchId;
        Guid companyId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var branch = await db.Branches.SingleAsync(b => b.Name == "Main Branch");
            branchId = branch.Id;
            companyId = branch.CompanyId;
        }
        Assert.Equal(session.CompanyId, companyId);

        // ---- admin mints a code; the shop box exchanges it ----
        var mint = await admin.PostJsonAsync("/api/print/agent/enroll-codes",
            new { branchId, name = "Flow Agent" });
        Assert.Equal(HttpStatusCode.OK, mint.StatusCode);
        var minted = await mint.ReadAsAsync<MintDto>();
        var code = minted.Code;
        Assert.False(string.IsNullOrWhiteSpace(code));

        var deviceId = Guid.NewGuid().ToString();
        var enroll = await client.PostJsonAsync("/api/print/agent/enroll",
            new { code, deviceId, name = "Flow Agent", version = "1.0.0" });
        Assert.Equal(HttpStatusCode.OK, enroll.StatusCode);
        var agent = await enroll.ReadAsAsync<EnrollDto>();

        var agentClient = host.CreateClient();
        agentClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", agent.Token);
        agentClient.DefaultRequestHeaders.Add("X-Device-Id", deviceId);

        // ---- the printer exists in Settings → Printers ----
        var connectionInfo = $"ZZ Flow Printer {_tag}";
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            db.Printers.Add(new Printer
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                BranchId = branchId,
                Name = "Flow Receipt",
                PrinterType = PrinterType.Receipt,
                ConnectionInfo = connectionInfo,
                IsEnabled = true,
            });
            await db.SaveChangesAsync();
        }

        // ---- the bill closes: POST /api/print enqueues a PENDING row ----
        var slipText = $"ZZflow{_tag} slip";
        var enqueue = await admin.PostJsonAsync("/api/print",
            new { printer = connectionInfo, text = slipText });
        Assert.Equal(HttpStatusCode.OK, enqueue.StatusCode);

        Guid jobId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var row = await db.PrintJobs.SingleAsync(j => j.Text == slipText);
            // Still Pending — nothing in this process drains (CloudRelay),
            // and the fixture's drainer lives in ANOTHER database.
            Assert.Equal(PrintJobStatus.Pending, row.Status);
            // Branch stamped from the Printers master at enqueue (§7.2).
            Assert.Equal(branchId, row.BranchId);
            jobId = row.Id;
        }

        // ---- the agent leases it (the Pending branch of the claim) ----
        var poll = await agentClient.PostJsonAsync("/api/print/agent/jobs",
            new { waitSeconds = 0, printers = new[] { connectionInfo }, version = "1.0.0" });
        Assert.True(poll.StatusCode == HttpStatusCode.OK,
            $"poll failed: {(int)poll.StatusCode} {await poll.Content.ReadAsStringAsync()}");
        var leased = await poll.ReadAsAsync<PollDto>();
        var job = Assert.Single(leased.Jobs);
        Assert.Equal(jobId, job.Id);
        Assert.Equal(slipText, job.Text);
        Assert.Equal(connectionInfo, job.Printer);
        Assert.True(job.LeaseExpiresAtUtc > DateTime.UtcNow, "the lease must outlive the poll");

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var row = await db.PrintJobs.SingleAsync(j => j.Id == jobId);
            Assert.Equal(PrintJobStatus.Leased, row.Status);
            Assert.Equal(agent.AgentId, row.LeasedBy);
            Assert.NotNull(row.LeasedUntilUtc);
        }

        // ---- paper (simulated): ack Success ----
        var ack = await agentClient.PostJsonAsync($"/api/print/agent/jobs/{jobId}/ack",
            new { outcome = "Success" });
        Assert.Equal(HttpStatusCode.OK, ack.StatusCode);

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var row = await db.PrintJobs.SingleAsync(j => j.Id == jobId);
            Assert.Equal(PrintJobStatus.Success, row.Status);
            Assert.NotNull(row.CompletedAtUtc);
        }

        // ---- terminal rows are never handed out again ----
        var rePoll = await agentClient.PostJsonAsync("/api/print/agent/jobs",
            new { waitSeconds = 0, printers = new[] { connectionInfo }, version = "1.0.0" });
        Assert.Equal(HttpStatusCode.OK, rePoll.StatusCode);
        Assert.Empty((await rePoll.ReadAsAsync<PollDto>()).Jobs);
    }

    public void Dispose()
    {
        // Pooling=false on every connection to this database, so this is the
        // only thing holding it open.
        var master = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(FreshConnectionString())
        {
            InitialCatalog = "master",
        }.ConnectionString;

        using var conn = new Microsoft.Data.SqlClient.SqlConnection(master);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"IF DB_ID(N'{_dbName}') IS NOT NULL " +
            $"BEGIN ALTER DATABASE [{_dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{_dbName}]; END";
        try { cmd.ExecuteNonQuery(); }
        catch (Microsoft.Data.SqlClient.SqlException) { /* already gone */ }
    }

    private sealed record MintDto(string Code, DateTime ExpiresAtUtc, Guid BranchId, string Name);

    private sealed record EnrollDto(
        string Token, DateTime ExpiresAtUtc, Guid AgentId, Guid CompanyId, Guid BranchId);

    private sealed record PollDto(List<AgentJobDto> Jobs);

    private sealed record AgentJobDto(
        Guid Id, string Printer, string DocName, string Text, string? QrPayload,
        int Copies, bool Cut, DateTime CreatedAtUtc, DateTime LeaseExpiresAtUtc);
}
