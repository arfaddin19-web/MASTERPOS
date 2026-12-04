using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Masters;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// SAAS-ROADMAP Phase 1: "confirm AuditTrailInterceptor stamps the right user
/// per request under load."
///
/// The interceptor is a SINGLETON that resolves the acting user from
/// IHttpContextAccessor (AsyncLocal-backed) at SaveChanges time — correct
/// under concurrency BY CONSTRUCTION, but that is exactly the kind of
/// property a refactor can silently destroy (caching the user in a field,
/// or resolving it once at construction) while every single-request test
/// keeps passing. So this pins it behaviourally: two DIFFERENT principals
/// fire overlapping requests, and every AuditTrail row must name its own
/// creator — a cross-contaminated row is the failure signature of a shared-
/// mutable-state regression.
///
/// It also exercises the temp-key patch path end-to-end: ProductCategory's
/// Id is store-generated (NEWSEQUENTIALID), so the interceptor writes the
/// "Created" row with a client temp Guid and patches it to the real Id in
/// SavedChangesAsync — if that patch ever stops working, every trail row for
/// a new entity becomes unreachable by EntityId and the assertions below
/// find zero rows.
///
/// Categories are the vehicle because they are a plain insert with no side
/// effects (no stock, no audit-log prose row) — the trail row is the only
/// record, so attribution can be asserted without filtering noise.
/// </summary>
[Collection(ApiCollection.Name)]
public class AuditTrailAttributionTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _tag;
    private readonly string _cashierUsername;
    private readonly string _categoryPrefix;
    private readonly Guid _cashierUserId;
    private readonly string _cashierToken;

    public AuditTrailAttributionTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _cashierUsername = $"zz-trail-{_tag}";
        // Unique per run so Dispose can delete exactly this run's rows.
        _categoryPrefix = $"ZZ Trail {_tag}";

        // A second principal is the whole point: with one user, a stale
        // cached identity would still stamp the "right" id and pass.
        // Created synchronously in the ctor so Dispose always cleans it up
        // even if the test body throws before its own cleanup runs.
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var cashierRoleId = db.Roles.IgnoreQueryFilters()
            .Where(r => r.CompanyId == fixture.CompanyId && r.Name == "Cashier")
            .Select(r => r.Id)
            .SingleAsync().GetAwaiter().GetResult();

        var created = fixture.AdminClient.PostJsonAsync("/api/auth/users", new CreateUserRequest(
            FullName: "ZZ Trail Cashier",
            Email: null,
            Username: _cashierUsername,
            Password: "TrailPass!123",
            RoleId: cashierRoleId,
            DefaultBranchId: null,
            EmployeeId: null)).GetAwaiter().GetResult();
        if (created.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException(
                $"Could not create the second test user: {(int)created.StatusCode} {created.Content.ReadAsStringAsync().GetAwaiter().GetResult()}");

        var anonymous = fixture.Factory.CreateClient();
        var login = anonymous.PostJsonAsync("/api/auth/login", new
        {
            // FixtureOrg: required by Cloud mode, ignored by OnPrem — one
            // payload works in both legs.
            org = fixture.FixtureOrg,
            username = _cashierUsername,
            password = "TrailPass!123",
        }).GetAwaiter().GetResult();
        if (login.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException(
                $"Cashier login failed: {(int)login.StatusCode} " +
                login.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        var session = login.Content.ReadFromJsonAsync<LoginResponse>().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("Cashier login returned no body.");
        _cashierUserId = session.UserId;
        _cashierToken = session.AccessToken;
    }

    [Fact]
    public async Task Concurrent_requests_from_two_users_each_stamp_their_own_user_on_the_trail()
    {
        var adminBearer = _fixture.AdminClient.DefaultRequestHeaders.Authorization!;
        var cashierBearer = new AuthenticationHeaderValue("Bearer", _cashierToken);

        // Interleave the two principals' requests in ONE WhenAll so their
        // SaveChanges genuinely overlap — sequential requests would prove
        // nothing a single-request test doesn't already prove.
        var sends = new List<(Task<System.Net.Http.HttpResponseMessage> Call, bool AsAdmin)>();
        for (var i = 0; i < 3; i++)
        {
            sends.Add((SendAsAsync(adminBearer, CategoryName("A", i)), AsAdmin: true));
            sends.Add((SendAsAsync(cashierBearer, CategoryName("B", i)), AsAdmin: false));
        }

        var responses = await Task.WhenAll(sends.Select(s => s.Call));
        foreach (var response in responses)
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Map each created category to the principal that MUST own its row.
        var expectedOwner = new Dictionary<Guid, Guid>();
        for (var i = 0; i < sends.Count; i++)
        {
            var dto = await responses[i].Content.ReadFromJsonAsync<ProductCategoryDto>();
            Assert.NotNull(dto);
            expectedOwner[dto!.Id] = sends[i].AsAdmin
                ? _fixture.AdminUserId
                : _cashierUserId;
        }

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        // No IgnoreQueryFilters needed: this scope has no HttpContext, so the
        // tenant provider is null and the context runs unscoped by design.
        var trail = await db.AuditTrailEntries
            .Where(t => t.EntityName == "Masters.ProductCategory"
                        && expectedOwner.Keys.Contains(t.EntityId))
            .ToListAsync();

        // Exactly one "Created" row per category, each attributed to ITS
        // creator: any row naming the other user is the cross-contamination
        // signature this test exists to catch.
        Assert.Equal(expectedOwner.Count, trail.Count);
        foreach (var (entityId, expectedUserId) in expectedOwner)
        {
            var row = Assert.Single(trail, t => t.EntityId == entityId);
            Assert.Equal("Created", row.Action);
            Assert.Equal(expectedUserId, row.UserId);
            Assert.Equal(_fixture.CompanyId, row.CompanyId);
        }
    }

    private string CategoryName(string lane, int index) => $"{_categoryPrefix} {lane}{index}";

    private async Task<System.Net.Http.HttpResponseMessage> SendAsAsync(
        AuthenticationHeaderValue bearer, string name)
    {
        var client = _fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = bearer;
        return await client.PostJsonAsync("/api/masters/categories",
            new CreateProductCategoryRequest(name, null));
    }

    public void Dispose()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();

        // Child -> parent: AuditTrail/AuditLog carry FKs to Users (UserId),
        // so their rows must go before the cashier user does. Category trail
        // rows are matched by EntityId (no FK to the category itself) and
        // this run's rows only — the fixture's own history is left alone.
        // The % lives INSIDE the parameter: a bare LIKE with no wildcard is
        // an equality match and would delete nothing.
        var namePattern = _categoryPrefix + "%";
        db.Database.ExecuteSqlInterpolated($"""
            DELETE FROM Utility.AuditTrail
                WHERE EntityId IN (SELECT Id FROM Masters.ProductCategories WHERE Name LIKE {namePattern})
                   OR EntityId = {_cashierUserId}
                   OR UserId = {_cashierUserId};
            DELETE FROM Utility.AuditLog WHERE EntityId = {_cashierUserId};
            DELETE FROM Masters.ProductCategories WHERE Name LIKE {namePattern};
            DELETE FROM Auth.Users WHERE Username = {_cashierUsername};
            """);
    }
}
