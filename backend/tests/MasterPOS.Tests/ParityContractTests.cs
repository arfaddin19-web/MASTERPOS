using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MasterPOS.Application.Setup;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// Slice 5 of docs/PARITY-PLAN.md — the parity gate as a TEST rather than a
/// claim.
///
/// The dual CI matrix proves each mode works; it does not prove the two modes
/// answer the *same* way, because a leg only ever sees its own host. This
/// boots an OnPrem host and a Cloud host against ONE throwaway database and
/// probes both with the same anonymous requests, so "identical" is asserted
/// directly:
///
///   * every anonymous endpoint answers with the same STATUS on both;
///   * the response bodies carry the SAME PROPERTY NAMES — a field that
///     exists on one host and not the other is exactly the fork this whole
///     plan exists to remove;
///   * `version` matches (both come from ApiVersion.Current(), so the two
///     can never drift);
///   * `localOrg` matches — the SAME database must advertise the SAME
///     organisation to both, which is what makes D4's login form identical;
///   * an authenticated-only endpoint rejects an anonymous caller the SAME
///     way on both (the wall is not mode-dependent).
///
/// The ONE difference asserted is the accepted one (D2/D4): `mode` reports
/// what the host was configured with, and that is deliberately allowed to
/// differ — it is the mode, not a behaviour.
///
/// Provisioning is one-shot per database and both hosts must see the same
/// rows, so both hosts are booted here rather than using the fixture's
/// (whose mode follows the CI leg).
/// </summary>
[Collection(ApiCollection.Name)]
public class ParityContractTests : IDisposable
{
    private readonly string _dbName = $"MasterPOSTests_Parity_{Guid.NewGuid():N}";

    private string FreshConnectionString()
    {
        var builder = new SqlConnectionStringBuilder(ApiTestFixture.ConnectionString)
        {
            InitialCatalog = _dbName,
            Pooling = false,
        };
        return builder.ConnectionString;
    }

    private static WebApplicationFactory<Program> CreateHost(string mode, string connectionString) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder
                .UseSetting("Deployment:Mode", mode)
                .UseSetting("ConnectionStrings:Default", connectionString)
                .UseSetting("License:PublicKey", string.Empty)
                .UseSetting("Logging:EventLog:LogLevel:Default", "None"));

    private static async Task<(int Status, string Body)> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static HashSet<string> Keys(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
    }

    private static string? Prop(string json, string name)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var p in doc.RootElement.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.Ordinal))
                return p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetString();
        return null;
    }

    private static string SetDiff(HashSet<string> a, HashSet<string> b) =>
        $"only-in-first=[{string.Join(",", a.Except(b))}] only-in-second=[{string.Join(",", b.Except(a))}]";

    [Fact]
    public async Task Anonymous_endpoints_answer_identically_on_both_hosts()
    {
        var connectionString = FreshConnectionString();

        // Schema BEFORE either host boots (the print-queue hosted service
        // queries on startup and stops a host against a missing database).
        var schemaOptions = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        using (var schemaDb = new MasterPosDbContext(schemaOptions))
        {
            await ApiTestFixture.EnsureSchemaAsync(schemaDb);
        }

        using var onPrem = CreateHost("OnPrem", connectionString);
        using var cloud = CreateHost("Cloud", connectionString);

        // One company, created through the wizard exactly as a real install
        // does it -- the shared fact both hosts must then report the same way.
        var setup = await onPrem.CreateClient().PostJsonAsync("/api/setup", new SetupCompanyRequest(
            CompanyName: "Parity Probe Cafe",
            RegisteredName: null,
            BusinessType: "Cafe",
            PanNumber: null,
            TaxRegistrationType: "Vat",
            VatRegistrationNumber: null,
            VatRatePercent: 13,
            PayrollEnabled: true,
            TdsEnabled: true,
            BillingEnabled: true,
            BillPrintingEnabled: true,
            BranchName: "Main Branch",
            City: null,
            Address: null,
            Phone: null,
            PaymentModes: null,
            Printers: null,
            AdminFullName: "Parity Owner",
            AdminUsername: "parity-owner",
            AdminPassword: "ParityPass!123",
            AdminEmail: null));
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var created = await setup.ReadAsAsync<SetupCompanyResponse>();

        var onPremClient = onPrem.CreateClient();
        var cloudClient = cloud.CreateClient();

        // ---- 1. every anonymous endpoint answers the same way ------------
        foreach (var route in new[] { "/api/app-info/version", "/api/health", "/api/license" })
        {
            var a = await GetAsync(onPremClient, route);
            var b = await GetAsync(cloudClient, route);
            Assert.True(a.Status == 200 && b.Status == 200,
                $"{route}: OnPrem={a.Status} Cloud={b.Status} (both must be 200)");
            Assert.True(a.Body.Length > 0 && b.Body.Length > 0, $"{route}: empty body");

            // Same PROPERTY NAMES: a field present on one host and absent on
            // the other is precisely the fork D2 exists to remove.
            var ka = Keys(a.Body);
            var kb = Keys(b.Body);
            Assert.True(ka.SetEquals(kb),
                $"{route}: the two hosts expose different fields. {SetDiff(ka, kb)}");

            // Same version everywhere -- both read ApiVersion.Current(), so
            // an "orphan API" can never show one build here and another there.
            Assert.Equal(Prop(a.Body, "version"), Prop(b.Body, "version"));
        }

        // ---- 2. the accepted difference, stated explicitly ---------------
        var infoA = await GetAsync(onPremClient, "/api/app-info/version");
        var infoB = await GetAsync(cloudClient, "/api/app-info/version");
        Assert.Equal("OnPrem", Prop(infoA.Body, "mode"));
        Assert.Equal("Cloud", Prop(infoB.Body, "mode"));

        // ---- 3. D4: the SAME database must tell both the same org --------
        // Mode-blind on purpose (SAAS-ROADMAP 4.2 rule 2): the answer is
        // "does this database hold one company", not "what mode am I in".
        // If these ever differ, the login form is about to differ too.
        Assert.Equal(created.Slug, Prop(infoA.Body, "localOrg"));
        Assert.Equal(Prop(infoA.Body, "localOrg"), Prop(infoB.Body, "localOrg"));
        Assert.Equal(Prop(infoA.Body, "localOrgName"), Prop(infoB.Body, "localOrgName"));

        // Neither host is behind a branded subdomain here, so the HOST signal
        // must be absent on both -- it is the thing that HIDES the field.
        Assert.True(string.IsNullOrEmpty(Prop(infoA.Body, "org")), "OnPrem must not advertise a host tenant");
        Assert.True(string.IsNullOrEmpty(Prop(infoB.Body, "org")), "a bare host must not advertise a host tenant");

        // ---- 4. health agrees about the database and the version ---------
        var healthA = await GetAsync(onPremClient, "/api/health");
        var healthB = await GetAsync(cloudClient, "/api/health");
        Assert.Equal("ok", Prop(healthA.Body, "status"));
        Assert.Equal("ok", Prop(healthB.Body, "status"));
        Assert.Equal("ok", Prop(healthA.Body, "database"));
        Assert.Equal("ok", Prop(healthB.Body, "database"));

        // ---- 5. the wall is the same on both -----------------------------
        // An Admin-only route with no token: identical rejection means the
        // auth stack did not fork with the mode either.
        var deniedA = await GetAsync(onPremClient, "/api/print/agent/status");
        var deniedB = await GetAsync(cloudClient, "/api/print/agent/status");
        Assert.Equal(deniedA.Status, deniedB.Status);
        Assert.Equal(401, deniedA.Status);
    }

    public void Dispose()
    {
        // Pooling=false on every connection to this database, so this is the
        // only thing holding it open.
        var master = new SqlConnectionStringBuilder(FreshConnectionString())
        {
            InitialCatalog = "master",
        }.ConnectionString;

        using var conn = new SqlConnection(master);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"IF DB_ID(N'{_dbName}') IS NOT NULL " +
            $"BEGIN ALTER DATABASE [{_dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{_dbName}]; END";
        try { cmd.ExecuteNonQuery(); }
        catch (SqlException) { /* already gone (partial init) — nothing to drop */ }
    }
}
