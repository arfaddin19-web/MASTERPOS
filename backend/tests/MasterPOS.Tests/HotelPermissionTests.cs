using System.Net;
using System.Reflection;
using MasterPOS.Api.Controllers;
using MasterPOS.Api.Features;
using MasterPOS.Application.Auth;
using MasterPOS.Domain.Common;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Tests;

/// <summary>
/// Static half of the hotel permission gate: every route the four hotel
/// controllers expose must be resolvable to a <see cref="PermissionFeature"/>
/// by <see cref="RequireHotelPermissionAttribute.HotelRouteFeatures"/>.
///
/// This exists because the gate is a route→feature TABLE, not 72 attributes —
/// a table can go stale. Adding an endpoint without mapping it fails here
/// (rather than shipping an unenforced route), and removing an entry that is
/// still routed fails the same way. No database needed: pure reflection.
/// </summary>
public class HotelPermissionCoverageTests
{
    private static readonly Type[] HotelControllers =
    [
        typeof(HotelMastersController),
        typeof(HotelFrontDeskController),
        typeof(HotelFolioController),
        typeof(HotelReportsController),
        typeof(HotelBanquetController),
        typeof(HotelCityLedgerController),
    ];

    [Fact]
    public void Every_hotel_route_is_covered_by_the_permission_gate()
    {
        var mapped = RequireHotelPermissionAttribute.HotelRouteFeatures;
        var seen = new List<string>();

        foreach (var controller in HotelControllers)
        {
            Assert.True(controller.GetCustomAttribute<RequireHotelPermissionAttribute>() is not null,
                $"{controller.Name} must carry [RequireHotelPermission]");

            var classRoute = controller.GetCustomAttribute<RouteAttribute>()?.Template ?? string.Empty;

            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                // Concrete verb attributes rather than the HttpMethodAttribute
                // base — the base type isn't resolvable from this test project's
                // reference set, the leaf types are.
                string? template;
                string verb;
                if (method.GetCustomAttribute<HttpGetAttribute>() is { } get) { template = get.Template; verb = "GET"; }
                else if (method.GetCustomAttribute<HttpPostAttribute>() is { } post) { template = post.Template; verb = "POST"; }
                else if (method.GetCustomAttribute<HttpPutAttribute>() is { } put) { template = put.Template; verb = "PUT"; }
                else if (method.GetCustomAttribute<HttpPatchAttribute>() is { } patch) { template = patch.Template; verb = "PATCH"; }
                else if (method.GetCustomAttribute<HttpDeleteAttribute>() is { } del) { template = del.Template; verb = "DELETE"; }
                else continue; // not an endpoint (constructors, helpers)

                var route = string.IsNullOrWhiteSpace(template)
                    ? classRoute
                    : template!.StartsWith('/') ? template : $"{classRoute}/{template}";

                var segments = route.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                Assert.True(segments.Length >= 3,
                    $"{controller.Name}.{method.Name} routes to '{route}', which the gate cannot resolve (needs api/hotel/<segment>).");

                Assert.Equal("api", segments[0]);
                Assert.Equal("hotel", segments[1]);
                Assert.True(mapped.ContainsKey(segments[2]),
                    $"{controller.Name}.{method.Name} routes to '{route}' but '{segments[2]}' has no entry in HotelRouteFeatures — add one or the endpoint is unenforced.");

                seen.Add($"{verb} {route}");
            }
        }

        // Sanity: the four controllers really are the 72-route surface, so a
        // silently-empty reflection pass can't make this test vacuously green.
        Assert.True(seen.Count >= 60, $"only {seen.Count} hotel routes were discovered — expected the full surface (~72).");
        Assert.Equal(seen.Count, seen.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void The_route_table_covers_both_hotel_route_trees()
    {
        var mapped = RequireHotelPermissionAttribute.HotelRouteFeatures;

        // Masters tree (api/hotel/<master>) and the nested trees
        // (api/hotel/front-desk/..., api/hotel/reports/...).
        foreach (var segment in new[]
                 {
                     "currencies", "exchange-rates", "room-types", "amenities", "floor-blocks", "rooms",
                     "guest-categories", "cancellation-policies", "rate-plans",
                     "guests", "reservations", "front-desk", "housekeeping", "night-audit",
                     "folios", "reports", "city-ledger", "banquet",
                 })
        {
            Assert.True(mapped.ContainsKey(segment), $"'{segment}' is missing from the hotel route table.");
        }

        // Every mapped value must be an actual Hotel* feature — a typo like
        // PermissionFeature.Billing would silently grant hotel screens to the
        // whole billing role.
        foreach (var (segment, feature) in mapped)
        {
            Assert.True(feature.ToString().StartsWith("Hotel", StringComparison.Ordinal),
                $"'{segment}' maps to non-hotel feature {feature}.");
        }
    }
}

/// <summary>
/// Behavioural half: the gate is the backend half of the role matrix, so it is
/// pinned the way the rest of the auth surface is — against the real host, the
/// real database and a real second login, never a mocked filter.
///
/// Three properties: a role with no hotel feature gets 403 on hotel routes only
/// (its other pages keep working), granting the feature opens that exact verb
/// and no more (view without create still refuses a POST), and Admin — which
/// <c>EnsureHotelPermissionsAsync</c> seeds at login — keeps full access.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelPermissionTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private static List<RolePermissionInput> FullFeatureMatrix(bool hotelView, bool hotelCreate) =>
        PermissionFeatures.All.Select(f =>
        {
            var isHotel = f.ToString().StartsWith("Hotel", StringComparison.Ordinal);
            var view = isHotel ? hotelView : true;
            var create = isHotel ? hotelCreate : true;
            return new RolePermissionInput(f.ToString(), view, create, create, create, create, create);
        }).ToList();

    private static RoleBillingPolicyInput DefaultBilling => new(false, false, false, false, null, null, null);

    private async Task<HttpClient> LoginAsAsync(string username, string password)
    {
        var anonymous = fixture.Factory.CreateClient();
        var login = await anonymous.PostJsonAsync("/api/auth/login", new LoginRequest(username, password, fixture.FixtureOrg));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.ReadAsAsync<LoginResponse>()).AccessToken;

        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Hotel_routes_refuse_a_role_without_the_feature_while_its_other_pages_keep_working()
    {
        var role = await (await Client.PostJsonAsync("/api/auth/roles",
            new UpsertRoleRequest(ApiTestFixture.Unique("NoHotel"), FullFeatureMatrix(hotelView: false, hotelCreate: false), DefaultBilling)))
            .ReadAsAsync<RoleDto>();

        var username = ApiTestFixture.Unique("nohotel").ToLowerInvariant();
        const string password = "NoHotel@12345!";
        await Client.PostJsonAsync("/api/auth/users",
            new CreateUserRequest("No Hotel User", null, username, password, role.Id, fixture.BranchId, null));

        var restricted = await LoginAsAsync(username, password);

        // Hotel route: refused, with the gate's own message.
        var hotel = await restricted.GetAsync("/api/hotel/currencies");
        Assert.Equal(HttpStatusCode.Forbidden, hotel.StatusCode);
        Assert.Contains("permission", await hotel.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // The SAME token on a non-hotel route still works — this is a
        // hotel-scoped gate, not a blanket lockout.
        var masters = await restricted.GetAsync("/api/masters/units");
        Assert.Equal(HttpStatusCode.OK, masters.StatusCode);

        // Admin (hotel features seeded at login) is unaffected.
        var admin = await Client.GetAsync("/api/hotel/currencies");
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
    }

    [Fact]
    public async Task Granting_the_feature_opens_the_view_verb_only_until_create_is_granted_too()
    {
        var role = await (await Client.PostJsonAsync("/api/auth/roles",
            new UpsertRoleRequest(ApiTestFixture.Unique("HotelViewOnly"), FullFeatureMatrix(hotelView: false, hotelCreate: false), DefaultBilling)))
            .ReadAsAsync<RoleDto>();

        var username = ApiTestFixture.Unique("hotelview").ToLowerInvariant();
        const string password = "HotelView@12345!";
        await Client.PostJsonAsync("/api/auth/users",
            new CreateUserRequest("Hotel View User", null, username, password, role.Id, fixture.BranchId, null));

        var user = await LoginAsAsync(username, password);

        // View granted on currencies, create still denied everywhere: the read
        // opens, every hotel write stays shut.
        var withView = PermissionFeatures.All.Select(f =>
        {
            var isHotel = f.ToString().StartsWith("Hotel", StringComparison.Ordinal);
            var view = !isHotel || f == PermissionFeature.HotelCurrency;
            var create = !isHotel;
            return new RolePermissionInput(f.ToString(), view, create, create, create, create, create);
        }).ToList();
        var grantView = await Client.PutJsonAsync($"/api/auth/roles/{role.Id}",
            new UpsertRoleRequest(role.Name, withView, DefaultBilling));
        Assert.Equal(HttpStatusCode.OK, grantView.StatusCode);

        var read = await user.GetAsync("/api/hotel/currencies");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var write = await user.PostJsonAsync("/api/hotel/amenities", new { name = ApiTestFixture.Unique("Gate Amenity") });
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);

        // Grant create (and the view that goes with it) on room types, and the
        // same POST goes through — permissions are read per request, so no
        // re-login is needed (the UI behaves the same).
        var withCreate = withView.Select(p => p.Feature == "HotelRoomType"
            ? p with { CanView = true, CanCreate = true }
            : p).ToList();
        var grantCreate = await Client.PutJsonAsync($"/api/auth/roles/{role.Id}",
            new UpsertRoleRequest(role.Name, withCreate, DefaultBilling));
        Assert.Equal(HttpStatusCode.OK, grantCreate.StatusCode);

        var writeAfter = await user.PostJsonAsync("/api/hotel/amenities", new { name = ApiTestFixture.Unique("Gate Amenity") });
        Assert.Equal(HttpStatusCode.OK, writeAfter.StatusCode);
    }
}
