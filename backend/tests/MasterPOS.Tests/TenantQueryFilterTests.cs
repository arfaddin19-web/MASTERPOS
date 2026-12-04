using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace MasterPOS.Tests;

/// <summary>
/// The global tenant query filter (SAAS-ROADMAP Phase 1).
///
/// <see cref="MasterPosDbContext"/> installs <c>HasQueryFilter</c> on every
/// entity carrying a CompanyId: <c>_tenantId == null || CompanyId == _tenantId</c>.
/// These tests pin the three behaviours that make it trustworthy:
///
///   1. a context scoped to company A sees ONLY A's rows, and one scoped to
///      B sees ONLY B's rows — the isolation itself;
///   2. an UN_SCOPED context (background services, login/setup) sees both —
///      the deliberate escape hatch, so the filter cannot silently starve the
///      print drainer or break first-run setup;
///   3. the production wiring: ambient JWT claims → HttpContextTenantProvider
///      → DbContext, authenticated = scoped, anonymous = unscoped.
///
/// THE TRAP THIS GUARDS: EF caches ONE model per context type, and the filter
/// expression captures the tenant from the context instance that FIRST built
/// that model. Every context here shares one <c>DbContextOptions</c> (resolved
/// from DI, same internal service provider, same model cache) — so if EF does
/// not rebind the captured value per query, whichever tenant built the model
/// first decides everyone's visibility and test 1 fails loudly instead of the
/// filter quietly leaking or hiding rows in production.
///
/// Seeds run as raw SQL so no AuditTrail rows pin the throwaway company, and
/// everything is deleted again in Dispose (CompanyId FKs are Restrict, so
/// units go before the company).
/// </summary>
[Collection(ApiCollection.Name)]
public class TenantQueryFilterTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly IServiceScope _scope;
    private readonly DbContextOptions<MasterPosDbContext> _options;

    private readonly Guid _companyB = Guid.NewGuid();
    private readonly string _tag = $"tqf-{Guid.NewGuid():N}"[..14];
    private readonly Guid _unitAId = Guid.NewGuid();
    private readonly Guid _unitBId = Guid.NewGuid();
    private readonly string _unitAName;
    private readonly string _unitBName;

    public TenantQueryFilterTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _unitAName = $"{_tag}-unitA";
        _unitBName = $"{_tag}-unitB";

        // One scope for the whole test: the options instance (and therefore
        // EF's internal service provider and model cache) is shared by every
        // context these tests build — including the DI-created ones in test 3.
        _scope = fixture.Factory.Services.CreateScope();
        _options = _scope.ServiceProvider.GetRequiredService<DbContextOptions<MasterPosDbContext>>();

        // Raw SQL: no change tracking, no AuditTrailInterceptor, nothing left
        // behind that cleanup would have to chase.
        using var seed = new MasterPosDbContext(_options);
        seed.Database.ExecuteSqlInterpolated($"""
            INSERT INTO Core.Companies
                (Id, Name, BusinessType, TaxRegistrationType,
                 TdsEnabled, BillingEnabled, BillPrintingEnabled, CbmsEnabled, HasBranches)
            VALUES
                ({_companyB}, {"ZZ Tenant Filter Probe " + _tag}, 'Trading', 'VAT',
                 0, 0, 0, 0, 0);
            INSERT INTO Masters.Units (Id, CompanyId, Name)
                VALUES ({_unitAId}, {_fixture.CompanyId}, {_unitAName});
            INSERT INTO Masters.Units (Id, CompanyId, Name)
                VALUES ({_unitBId}, {_companyB}, {_unitBName});
            """);
    }

    /// <summary>Tenant stub — lets a directly-constructed context claim any
    /// company without going through HTTP claims.</summary>
    private sealed record StubTenant(Guid? Id) : ITenantProvider
    {
        public Guid? CompanyId => Id;
    }

    private async Task<List<string>> UnitNamesAsync(MasterPosDbContext db) =>
        await db.Units
            .Where(u => u.Name.StartsWith(_tag))
            .Select(u => u.Name)
            .OrderBy(n => n)
            .ToListAsync();

    [Fact]
    public async Task Each_tenant_context_sees_only_its_own_rows()
    {
        // Company A (the fixture's) — must see its unit and NOT B's.
        using var dbA = new MasterPosDbContext(_options, new StubTenant(_fixture.CompanyId));
        Assert.Equal(new[] { _unitAName }, await UnitNamesAsync(dbA));

        // Company B — must see its unit and NOT A's. This is the assertion
        // that fails if the model cache baked in the first builder's tenant.
        using var dbB = new MasterPosDbContext(_options, new StubTenant(_companyB));
        Assert.Equal(new[] { _unitBName }, await UnitNamesAsync(dbB));

        // WHY THE ISOLATION ABOVE MEANS ANYTHING: both contexts must be
        // reading the ONE cached model (same options → same internal service
        // provider → same model cache). If EF handed each context its own
        // model, the filter would be baked per instance, isolation would pass
        // trivially here, and production — where the model IS shared across
        // every request — could still leak. Sharing + isolation together is
        // what proves EF rebinds the captured tenant per query.
        Assert.True(
            ReferenceEquals(dbA.Model, dbB.Model),
            "Expected one shared cached model; if each context built its own, " +
            "these isolation assertions do not describe production behaviour.");
    }

    [Fact]
    public async Task An_unscoped_context_sees_every_company()
    {
        // The background/login path: no tenant provider at all. Both units
        // must be visible or the print drainer would only ever drain the
        // first company's jobs and setup could not see that it already ran.
        using var db = new MasterPosDbContext(_options);
        var seen = await UnitNamesAsync(db);
        Assert.Equal(2, seen.Count);
        Assert.Contains(_unitAName, seen);
        Assert.Contains(_unitBName, seen);
    }

    [Fact]
    public async Task Ambient_claims_scope_a_di_created_context()
    {
        var accessor = _scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        try
        {
            // AUTHENTICATED as company A → the production wiring
            // (claims → HttpContextTenantProvider → DbContext) must scope.
            SignInAs(_fixture.CompanyId);
            using (var scope = _scope.ServiceProvider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
                Assert.Equal(new[] { _unitAName }, await UnitNamesAsync(db));
            }

            // AUTHENTICATED as company B → same wiring, other tenant.
            SignInAs(_companyB);
            using (var scope = _scope.ServiceProvider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
                Assert.Equal(new[] { _unitBName }, await UnitNamesAsync(db));
            }

            // ANONYMOUS (login/setup/background) → unscoped by design.
            accessor.HttpContext = new DefaultHttpContext(); // no principal
            using (var scope = _scope.ServiceProvider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
                Assert.Equal(2, (await UnitNamesAsync(db)).Count);
            }
        }
        finally
        {
            // NEVER leak an ambient principal: a later test resolving a DI
            // context would inherit it and be scoped to the wrong company.
            accessor.HttpContext = null;
        }
    }

    private void SignInAs(Guid companyId)
    {
        var accessor = _scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var identity = new ClaimsIdentity(
            new[] { new Claim("companyId", companyId.ToString()) },
            authenticationType: "TestAuth");
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
    }

    public void Dispose()
    {
        // Ambient principal first — same reason as the finally above.
        _scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = null;

        // Units before company (CompanyId FK is Restrict), raw SQL so a
        // failure here is a plain delete, not a tracked-entity fight.
        using var db = new MasterPosDbContext(_options);
        db.Database.ExecuteSqlInterpolated($"""
            DELETE FROM Masters.Units WHERE Id IN ({_unitAId}, {_unitBId});
            DELETE FROM Core.Companies WHERE Id = {_companyB};
            """);

        _scope.Dispose();
    }
}
