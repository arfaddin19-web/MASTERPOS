using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MasterPOS.Application.Auth;
using MasterPOS.Domain.Auth;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// Org-code login (SAAS-ROADMAP §4.5, decision D2) — the mechanism a mobile
/// app or any subdomain-less client uses to answer "which company am I?".
///
/// THE SCENARIO THIS EXISTS FOR (§4.6): two tenants both own the username
/// <c>test-admin</c>. The old lookup was global-by-username, so that state
/// either threw (SingleOrDefault on two rows) or — if someone "fixed" it with
/// FirstOrDefault — logged you into the WRONG company. The unique index has
/// always been (CompanyId, Username), so the schema expected it; only the
/// lookup was wrong. These tests seed exactly that collision and prove the
/// org code now disambiguates it.
///
/// Runs against a SECOND host booted with <c>Deployment:Mode=Cloud</c>, which
/// is the point: it exercises the real Program.cs wiring (mode →
/// ITenantResolver selection), the controller's JSON binding of <c>org</c>,
/// and AuthService's scoped lookup end-to-end — not just the resolver in
/// isolation. The connection string reaches that host through UseSetting,
/// which demonstrably outranks appsettings.json (the fixture's own
/// ConnectionStrings:Default works the same way, or every test would be
/// running against the production MasterPOS database).
///
/// Seeds are raw SQL (no AuditTrail rows to chase) and everything is deleted
/// again in Dispose — CompanyId FKs are Restrict, so children go first.
/// </summary>
[Collection(ApiCollection.Name)]
public class LoginOrgCodeTests : IDisposable
{
    private const string PasswordB = "CloudTenant!123";

    private readonly ApiTestFixture _fixture;
    private readonly IServiceScope _scope;

    private readonly Guid _companyB = Guid.NewGuid();
    private readonly Guid _roleB = Guid.NewGuid();
    private readonly Guid _userB = Guid.NewGuid();
    private readonly string _slugA;
    private readonly string _slugB;
    private readonly string? _originalFixtureSlug;

    public LoginOrgCodeTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _scope = fixture.Factory.Services.CreateScope();

        // Lowercase: CloudTenantResolver lowercases the incoming code, and a
        // CS-collation database would otherwise miss a mixed-case row.
        _slugA = $"tqfa{Guid.NewGuid():N}";
        _slugB = $"tqfb{Guid.NewGuid():N}";

        // Same username as the fixture's own admin in BOTH companies — the
        // §4.6 collision. Different passwords so a wrong-company match is
        // detectable as a password failure, not a silent success.
        var db = _scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var hasher = _scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        var hashB = hasher.HashPassword(new User { Username = ApiTestFixture.AdminUsername }, PasswordB);

        // Capture the fixture company's CURRENT slug so Dispose restores it
        // EXACTLY — restoring NULL instead would strand every later Cloud-mode
        // login that passes the fixture's captured FixtureOrg (and a NULL slug
        // makes a company unloggable in Cloud mode at all).
        _originalFixtureSlug = db.Companies
            .Where(c => c.Id == fixture.CompanyId)
            .Select(c => c.Slug)
            .Single();

        db.Database.ExecuteSqlInterpolated($"""
            UPDATE Core.Companies SET Slug = {_slugA} WHERE Id = {_fixture.CompanyId};
            INSERT INTO Core.Companies
                (Id, Name, Slug, BusinessType, TaxRegistrationType,
                 TdsEnabled, BillingEnabled, BillPrintingEnabled, CbmsEnabled, HasBranches)
            VALUES
                ({_companyB}, {"ZZ Org Login Probe " + _slugB}, {_slugB}, 'Trading', 'VAT',
                 0, 0, 0, 0, 0);
            INSERT INTO Auth.Roles (Id, CompanyId, Name)
                VALUES ({_roleB}, {_companyB}, 'ZZ Org Probe Role');
            INSERT INTO Auth.Users (Id, CompanyId, RoleId, FullName, Username, PasswordHash, IsActive)
                VALUES ({_userB}, {_companyB}, {_roleB}, 'ZZ Org Probe User',
                        {ApiTestFixture.AdminUsername}, {hashB}, 1);
            """);
    }

    /// <summary>A Cloud-mode host over the SAME database — this is what makes
    /// the tests below prove Program.cs's mode→strategy wiring, not just the
    /// resolver classes in isolation.</summary>
    private WebApplicationFactory<Program> CreateCloudHost() =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder
                .UseSetting("Deployment:Mode", "Cloud")
                .UseSetting("ConnectionStrings:Default", ApiTestFixture.ConnectionString)
                .UseSetting("License:PublicKey", string.Empty)
                .UseSetting("Logging:EventLog:LogLevel:Default", "None"));

    private static async Task<string> MessageAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("message").GetString() ?? "";
    }

    [Fact]
    public async Task Cloud_login_picks_the_right_company_for_a_shared_username()
    {
        using var host = CreateCloudHost();
        var client = host.CreateClient();

        // Company A (this install's own): the ORIGINAL credentials must still
        // work even though a second company now owns the same username —
        // without org scoping this query matches two rows and throws.
        var loginA = await client.PostJsonAsync("/api/auth/login", new
        {
            org = _slugA,
            username = ApiTestFixture.AdminUsername,
            password = ApiTestFixture.AdminPassword,
        });
        Assert.Equal(HttpStatusCode.OK, loginA.StatusCode);
        Assert.Equal(_fixture.CompanyId, (await loginA.ReadAsAsync<LoginResponse>()).CompanyId);

        // Company B: same username, different org code → B's user, B's id.
        var loginB = await client.PostJsonAsync("/api/auth/login", new
        {
            org = _slugB,
            username = ApiTestFixture.AdminUsername,
            password = PasswordB,
        });
        Assert.Equal(HttpStatusCode.OK, loginB.StatusCode);
        Assert.Equal(_companyB, (await loginB.ReadAsAsync<LoginResponse>()).CompanyId);
    }

    [Fact]
    public async Task Cloud_login_checks_the_password_inside_the_resolved_company()
    {
        using var host = CreateCloudHost();
        var client = host.CreateClient();

        // B's org code + A's password → rejected: resolving the tenant must
        // scope the credential check too, not merely pick which row to read.
        var crossB = await client.PostJsonAsync("/api/auth/login", new
        {
            org = _slugB,
            username = ApiTestFixture.AdminUsername,
            password = ApiTestFixture.AdminPassword,
        });
        Assert.Equal(HttpStatusCode.Unauthorized, crossB.StatusCode);

        // ...and the mirror: A's org code + B's password.
        var crossA = await client.PostJsonAsync("/api/auth/login", new
        {
            org = _slugA,
            username = ApiTestFixture.AdminUsername,
            password = PasswordB,
        });
        Assert.Equal(HttpStatusCode.Unauthorized, crossA.StatusCode);
    }

    [Fact]
    public async Task Cloud_login_without_an_org_code_names_the_missing_field()
    {
        using var host = CreateCloudHost();
        var client = host.CreateClient();

        var response = await client.PostJsonAsync("/api/auth/login", new
        {
            username = ApiTestFixture.AdminUsername,
            password = ApiTestFixture.AdminPassword,
        });

        // A missing field is a client bug the operator can fix, and it leaks
        // nothing about any tenant — so it gets its own explicit message.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Organisation code is required.", await MessageAsync(response));
    }

    [Fact]
    public async Task Cloud_login_with_an_unknown_org_is_indistinguishable_from_a_bad_password()
    {
        using var host = CreateCloudHost();
        var client = host.CreateClient();

        // Unknown org code...
        var unknownOrg = await client.PostJsonAsync("/api/auth/login", new
        {
            org = "no-such-shop",
            username = ApiTestFixture.AdminUsername,
            password = ApiTestFixture.AdminPassword,
        });
        Assert.Equal(HttpStatusCode.Unauthorized, unknownOrg.StatusCode);

        // ...must be byte-identical to a plain wrong password, or the
        // difference is a tenant-existence oracle (§4.6 enumeration rule:
        // never "company not found" vs "bad password").
        var badPassword = await client.PostJsonAsync("/api/auth/login", new
        {
            org = _slugA,
            username = ApiTestFixture.AdminUsername,
            password = "definitely-wrong",
        });
        Assert.Equal(HttpStatusCode.Unauthorized, badPassword.StatusCode);

        Assert.Equal("Invalid username or password.", await MessageAsync(unknownOrg));
        Assert.Equal(await MessageAsync(badPassword), await MessageAsync(unknownOrg));
    }

    [Fact]
    public async Task Cloud_login_ignores_a_stale_token_for_another_company()
    {
        using var host = CreateCloudHost();
        var client = host.CreateClient();

        // Carry company A's still-valid token while logging into company B.
        // The ambient tenant filter would scope Users to A and hide B's user
        // (→ "wrong password" for a correct one) — which is exactly why
        // AuthService's lookup runs IgnoreQueryFilters: login RESOLVES the
        // tenant, it must never be pre-scoped by whatever token arrived.
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                org = _slugB,
                username = ApiTestFixture.AdminUsername,
                password = PasswordB,
            }),
        };
        var staleToken = _fixture.AdminClient.DefaultRequestHeaders.Authorization?.Parameter;
        Assert.False(string.IsNullOrEmpty(staleToken), "Expected the fixture's admin token.");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staleToken);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(_companyB, (await response.ReadAsAsync<LoginResponse>()).CompanyId);
    }

    public void Dispose()
    {
        // Ambient principal first — a leaked one would tenant-scope every
        // later test that resolves a DbContext without setting its own.
        _scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = null;

        // Raw SQL, children before parents (CompanyId/UserId FKs are Restrict).
        // Scoped to company B only: the fixture company's audit rows are shared
        // history every login writes, not my litter — deleting them would
        // destroy rows other tests may assert on.
        var db = _scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        db.Database.ExecuteSqlInterpolated($"""
            DELETE FROM Utility.AuditTrail WHERE CompanyId = {_companyB};
            DELETE FROM Utility.AuditLog WHERE CompanyId = {_companyB};
            DELETE FROM Auth.RolePermissions WHERE RoleId = {_roleB};
            DELETE FROM Auth.RoleBillingPolicies WHERE RoleId = {_roleB};
            DELETE FROM Auth.Users WHERE Id = {_userB};
            DELETE FROM Auth.Roles WHERE Id = {_roleB};
            DELETE FROM Core.Companies WHERE Id = {_companyB};
            UPDATE Core.Companies SET Slug = {_originalFixtureSlug} WHERE Id = {_fixture.CompanyId};
            """);

        _scope.Dispose();
    }
}

/// <summary>
/// The OnPrem half of the org-code work (roadmap §4.2 rule 3: OnPrem is the
/// default and must stay byte-for-byte identical).
///
/// Deliberately a SEPARATE class with NO seeding: OnPrem's lookup is
/// unscoped-by-design because <c>SetupService</c> enforces exactly one company
/// per install, so a duplicate username cannot exist there. Running these
/// against <see cref="LoginOrgCodeTests"/>'s two-company collision would test
/// a state production OnPrem can never reach (and would 500 on
/// SingleOrDefault). Same collection as that class, so the two are
/// serialized — the collision seed is always cleaned up before these run.
/// </summary>
[Collection(ApiCollection.Name)]
public class OnPremLoginTests
{
    private readonly ApiTestFixture _fixture;

    public OnPremLoginTests(ApiTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task OnPrem_login_ignores_the_org_field_entirely()
    {
        // An EXPLICIT OnPrem host: the fixture follows the CI leg's
        // DEPLOYMENT__MODE, so on the Cloud leg it would (correctly) REJECT an
        // unknown org — the ignore contract must be proven against a host
        // this test controls. An org code must change NOTHING in OnPrem: the
        // field is hidden in that mode, every existing client omits it, and
        // an upgrade must be a no-op. If this fails, OnPrem login has started
        // depending on the cloud-only field.
        using var host = _fixture.CreateModeHost("OnPrem");
        var response = await host.CreateClient().PostJsonAsync("/api/auth/login", new
        {
            org = "ignored-in-onprem",
            username = ApiTestFixture.AdminUsername,
            password = ApiTestFixture.AdminPassword,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(_fixture.CompanyId, (await response.ReadAsAsync<LoginResponse>()).CompanyId);
    }

    [Fact]
    public async Task OnPrem_resolver_returns_null_for_any_org_code()
    {
        // null = "do not scope the lookup" — the whole OnPrem contract.
        var resolver = new OnPremTenantResolver();
        Assert.Null(await resolver.ResolveAsync(null, null));
        Assert.Null(await resolver.ResolveAsync("anything-at-all", null));
        // ...and the branded-host path is equally a no-op there (11/24).
        Assert.Null(await resolver.ResolveAsync(null, "kathmanducafe.mpossoftware.test"));
        Assert.Null(await resolver.ResolveHostAsync("kathmanducafe.mpossoftware.test"));
    }
}
