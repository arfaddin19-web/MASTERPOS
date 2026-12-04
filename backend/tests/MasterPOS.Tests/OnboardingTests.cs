using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Setup;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// Cloud onboarding (SAAS-ROADMAP Phase 1) — the admin-only, repeatable
/// counterpart to the one-shot setup wizard.
///
/// THE TEST THAT MATTERS is <see cref="Cloud_onboarding_creates_a_tenant_that_can_log_in_with_its_org_code"/>:
/// it provisions a tenant and then logs in as that tenant's admin USING THE
/// ORG CODE THE ENDPOINT RETURNED. That is the whole feature — an org code
/// that does not round-trip into a working session is a tenant that cannot
/// open its own till, and no amount of unit-testing the slug validator would
/// catch that.
///
/// The two gates are isolated deliberately so a failure names its cause:
/// the ROLE gate runs on a Cloud host (where the mode check passes, so a 403
/// can only come from [Authorize(Roles="Admin")]), and the MODE gate runs on
/// the fixture host (OnPrem, where the caller IS an Admin, so a 403 can only
/// come from the Cloud-only check).
///
/// Seeds carry a per-instance tag and Dispose deletes by NAME rather than by
/// a parsed id, so a test that dies mid-way still cleans up its own tenants.
/// </summary>
[Collection(ApiCollection.Name)]
public class OnboardingTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _tag;
    private readonly string _companyName;
    private readonly string _cashierUsername;
    private readonly string _adminUsername;
    private readonly string _fixtureSlug;
    private readonly string? _originalFixtureSlug;

    public OnboardingTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _companyName = $"ZZ Onboard {_tag}";
        _adminUsername = $"zz-cloud-admin-{_tag}";
        _cashierUsername = $"zz-cashier-{_tag}";
        _fixtureSlug = $"zz-fixture-{_tag}";

        // The fixture company needs an org code so the cashier created in it
        // can log in on a Cloud host — Cloud login REQUIRES the org field.
        // Dispose restores whatever was there (NOT NULL: in Cloud mode the
        // fixture's captured FixtureOrg must keep resolving for every login
        // that runs after this class, and a NULL slug makes the company
        // unloggable in Cloud mode at all).
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        _originalFixtureSlug = db.Companies
            .Where(c => c.Id == fixture.CompanyId)
            .Select(c => c.Slug)
            .Single();
        db.Database.ExecuteSqlInterpolated(
            $"UPDATE Core.Companies SET Slug = {_fixtureSlug} WHERE Id = {fixture.CompanyId}");
    }

    /// <summary>Cloud-mode host over the SAME database — this is what makes
    /// these tests prove the real Program.cs mode wiring rather than the
    /// resolver classes in isolation (same mechanism as LoginOrgCodeTests).</summary>
    private WebApplicationFactory<Program> CreateCloudHost() =>
        _fixture.CreateModeHost("Cloud");

    /// <summary>Bearer token for the fixture's Admin, who is an Admin on the
    /// FIXTURE's company — onboarding needs an Admin role and nothing more
    /// (a provisioning vendor's own account).</summary>
    private AuthenticationHeaderValue AdminBearer() =>
        _fixture.AdminClient.DefaultRequestHeaders.Authorization!;

    private HttpClient CloudAdminClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = AdminBearer();
        return client;
    }

    private OnboardCompanyRequest NewTenantRequest(string slug) => new(
        CompanyName: _companyName,
        Slug: slug,
        BusinessType: "Cafe",
        AdminFullName: "Cloud Owner",
        AdminUsername: _adminUsername,
        AdminPassword: "CloudPass!123");

    [Fact]
    public async Task Cloud_onboarding_creates_a_tenant_that_can_log_in_with_its_org_code()
    {
        using var host = CreateCloudHost();
        var admin = CloudAdminClient(host);

        var slug = $"zz-cafe-{_tag}";
        var onboarded = await admin.PostJsonAsync("/api/onboarding", NewTenantRequest(slug));
        Assert.Equal(HttpStatusCode.OK, onboarded.StatusCode);

        var created = await onboarded.ReadAsAsync<SetupCompanyResponse>();
        Assert.Equal(slug, created.Slug);

        // The point of the feature: the new tenant's admin signs in with the
        // org code the endpoint handed back, and the session belongs to the
        // NEW company — not the fixture's.
        var anonymous = host.CreateClient();
        var login = await anonymous.PostJsonAsync("/api/auth/login", new
        {
            org = slug,
            username = _adminUsername,
            password = "CloudPass!123",
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var session = await login.ReadAsAsync<LoginResponse>();
        Assert.Equal(created.CompanyId, session.CompanyId);
        Assert.NotEqual(_fixture.CompanyId, session.CompanyId);
    }

    [Fact]
    public async Task Cloud_onboarding_rejects_a_duplicate_org_code()
    {
        using var host = CreateCloudHost();
        var admin = CloudAdminClient(host);

        var slug = $"zz-dupe-{_tag}";
        var first = await admin.PostJsonAsync("/api/onboarding", NewTenantRequest(slug));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Same code again: the unique filtered index is the hard backstop, but
        // the caller deserves the clear message rather than a 500.
        var second = await admin.PostJsonAsync("/api/onboarding", NewTenantRequest(slug));
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Contains("already in use", await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cloud_onboarding_rejects_a_malformed_org_code()
    {
        using var host = CreateCloudHost();
        var admin = CloudAdminClient(host);

        // Underscore and "!" are not valid in an org code — and unlike the
        // name-derived path, an EXPLICIT code is rejected rather than
        // silently rewritten: the vendor chose it, so they must be told.
        var response = await admin.PostJsonAsync("/api/onboarding",
            NewTenantRequest($"bad_code!{_tag}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("lowercase letters, digits and hyphens",
            await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cloud_onboarding_normalises_the_org_code_to_lowercase()
    {
        using var host = CreateCloudHost();
        var admin = CloudAdminClient(host);

        // The login side lowercases the incoming code too, so both ends must
        // converge — what the response returns is what the tenant types in.
        var mixed = $"ZZ-Cafe-{_tag}";
        var response = await admin.PostJsonAsync("/api/onboarding",
            NewTenantRequest(mixed));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var created = await response.ReadAsAsync<SetupCompanyResponse>();
        Assert.Equal(mixed.ToLowerInvariant(), created.Slug);
    }

    [Fact]
    public async Task Onboarding_requires_the_admin_role()
    {
        using var host = CreateCloudHost();
        var admin = CloudAdminClient(host);

        // Create the cashier INSIDE the fixture company (it has a slug, so the
        // cashier can log in on this Cloud host where the org field is
        // mandatory).
        var cashierRoleId = await CashierRoleIdAsync();
        var created = await admin.PostJsonAsync("/api/auth/users", new CreateUserRequest(
            FullName: "ZZ Cashier",
            Email: null,
            Username: _cashierUsername,
            Password: "CashierPass!123",
            RoleId: cashierRoleId,
            DefaultBranchId: null,
            EmployeeId: null));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        // Sign in as the cashier on the Cloud host...
        var anonymous = host.CreateClient();
        var login = await anonymous.PostJsonAsync("/api/auth/login", new
        {
            org = _fixtureSlug,
            username = _cashierUsername,
            password = "CashierPass!123",
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await login.ReadAsAsync<LoginResponse>();

        // ...and attempt to onboard. Authentication succeeds (the role filter
        // runs after it), so a 403 here can ONLY be [Authorize(Roles=...)] —
        // which is exactly the gate being asserted.
        var cashier = host.CreateClient();
        cashier.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session.AccessToken);
        var attempt = await cashier.PostJsonAsync("/api/onboarding",
            NewTenantRequest($"zz-forbidden-{_tag}"));

        Assert.Equal(HttpStatusCode.Forbidden, attempt.StatusCode);
    }

    [Fact]
    public async Task Onboarding_is_forbidden_on_an_onprem_install()
    {
        // An EXPLICIT OnPrem host: the fixture follows the CI leg's
        // DEPLOYMENT__MODE, so on the Cloud leg it would (correctly) ALLOW
        // onboarding — the 403 must be proven against a host this test
        // controls. The fixture admin passes the role gate (they ARE an
        // Admin), so the 403 can only come from the mode check — the guard
        // that stops a second company from breaking an install whose login
        // assumes exactly one.
        using var host = _fixture.CreateModeHost("OnPrem");
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = AdminBearer();

        var response = await client.PostJsonAsync("/api/onboarding",
            NewTenantRequest($"zz-onprem-{_tag}"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("Cloud mode", await response.Content.ReadAsStringAsync());
    }

    private async Task<Guid> CashierRoleIdAsync()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        // IgnoreQueryFilters: this lookup is about the fixture's OWN company
        // and must not be affected by whatever ambient principal a previous
        // test in this collection left behind.
        return await db.Roles.IgnoreQueryFilters()
            .Where(r => r.CompanyId == _fixture.CompanyId && r.Name == "Cashier")
            .Select(r => r.Id)
            .SingleAsync();
    }

    public void Dispose()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();

        // Strict child -> parent order: a statement that violates an FK is
        // TERMINATED (not skipped), which then cascades into the next failure
        // up the chain -- this ordering bug produced three bogus "failures"
        // whose assertions had actually passed.
        //   Audit* (UserId/CompanyId) -> Users (RoleId, CompanyId) ->
        //   Role* (RoleId) -> Roles (CompanyId) -> company-owned rows -> Company.
        // Deleting by NAME, not by a parsed id: a test that dies before
        // reading its response still cleans up every tenant it created.
        db.Database.ExecuteSqlInterpolated($"""
            DELETE FROM Utility.AuditTrail
                WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName})
                   OR EntityId IN (SELECT Id FROM Auth.Users WHERE Username = {_cashierUsername});
            DELETE FROM Utility.AuditLog
                WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName})
                   OR EntityId IN (SELECT Id FROM Auth.Users WHERE Username = {_cashierUsername});
            DELETE FROM Auth.Users WHERE Username = {_cashierUsername};
            DELETE FROM Auth.Users WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Auth.RolePermissions
                WHERE RoleId IN (SELECT Id FROM Auth.Roles WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName}));
            DELETE FROM Auth.RoleBillingPolicies
                WHERE RoleId IN (SELECT Id FROM Auth.Roles WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName}));
            DELETE FROM Auth.Roles WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            -- Hotel children seeded by SetupService.CreateCompanyAsync (added
            -- 12/2/2026): must go before Branches (RatePlans -> Branches FK)
            -- and Companies (Currencies/GuestCategories/RatePlans -> Companies).
            DELETE FROM Hotel.RatePlans
                WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Hotel.GuestCategories
                WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Hotel.Currencies
                WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Core.Branches WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Core.FiscalYears WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Masters.ChartOfAccounts WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Core.PrintFormatSettings WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Utility.PaymentModes WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Utility.Printers WHERE CompanyId IN (SELECT Id FROM Core.Companies WHERE Name = {_companyName});
            DELETE FROM Core.Companies WHERE Name = {_companyName};
            UPDATE Core.Companies SET Slug = {_originalFixtureSlug} WHERE Id = {_fixture.CompanyId};
            """);
    }
}
