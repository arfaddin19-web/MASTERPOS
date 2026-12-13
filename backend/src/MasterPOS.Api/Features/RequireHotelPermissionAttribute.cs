using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace MasterPOS.Api.Features;

/// <summary>
/// Server-side permission gate for the Hotel (HMS) endpoints — the backend half
/// of the Settings → Users &amp; Roles matrix. The frontend has always hidden
/// hotel screens behind the 11 <see cref="PermissionFeature.Hotel*"/> features,
/// but the controllers carried only <c>[Authorize]</c>, so any authenticated
/// role (a Waiter, a Cashier) could call <c>api/hotel/*</c> directly. This
/// closes that: the caller's ROLE is resolved inside their own company and the
/// request is refused 403 unless the matrix grants the feature the route needs
/// for that HTTP verb.
///
/// Two deliberate design points:
/// <list type="bullet">
/// <item>The route → feature mapping lives in ONE table (<see cref="HotelRouteFeatures"/>)
/// instead of 72 attributes, and <c>HotelPermissionCoverageTests</c> reflects over the
/// four controllers to prove every route is covered — a new hotel endpoint that
/// forgets to be mapped fails the build rather than shipping unenforced.</item>
/// <item>There is NO "Admin bypass by name": the matrix is the single source of
/// truth, exactly like the UI. The Admin role is granted every hotel feature by
/// <c>DefaultRolesService.EnsureHotelPermissionsAsync</c> at setup/login/roles-list,
/// so Admin keeps full access without a second rule that could drift.</item>
/// </list>
///
/// Runs as an authorization filter, i.e. after JWT auth, so the caller is already
/// identified. A caller with no company/role claims gets 403 (never a 500).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireHotelPermissionAttribute : Attribute, IAuthorizationFilter
{
    /// <summary>HTTP verb → the matrix column that verb needs.</summary>
    private static PermissionAction RequiredAction(HttpContext context) =>
        context.Request.Method.ToUpperInvariant() switch
        {
            "GET" => PermissionAction.View,
            "POST" => PermissionAction.Create,
            "PUT" or "PATCH" => PermissionAction.Edit,
            "DELETE" => PermissionAction.Delete,
            _ => PermissionAction.View,
        };

    /// <summary>
    /// First path segment after <c>/api/hotel/</c> → the feature that governs it.
    /// Front-desk operations that share a screen (check-in, check-out, stays,
    /// arrivals, room board) all sit behind <see cref="PermissionFeature.HotelFrontDesk"/>,
    /// matching the nav section that groups them.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, PermissionFeature> HotelRouteFeatures =
        new Dictionary<string, PermissionFeature>(StringComparer.OrdinalIgnoreCase)
        {
            // Masters — mirrors the /hotel/:tab feature gates in HotelPage.tsx
            ["currencies"] = PermissionFeature.HotelCurrency,
            ["exchange-rates"] = PermissionFeature.HotelCurrency,
            ["room-types"] = PermissionFeature.HotelRoomType,
            ["amenities"] = PermissionFeature.HotelRoomType,
            ["floor-blocks"] = PermissionFeature.HotelRoomType,
            ["rooms"] = PermissionFeature.HotelRoom,
            ["guest-categories"] = PermissionFeature.HotelGuestCategory,
            ["cancellation-policies"] = PermissionFeature.HotelCancellationPolicy,
            ["rate-plans"] = PermissionFeature.HotelRatePlan,
            // Front desk
            ["guests"] = PermissionFeature.HotelGuest,
            ["reservations"] = PermissionFeature.HotelReservation,
            ["front-desk"] = PermissionFeature.HotelFrontDesk,
            ["housekeeping"] = PermissionFeature.HotelHousekeeping,
            ["night-audit"] = PermissionFeature.HotelNightAudit,
            ["city-ledger"] = PermissionFeature.HotelFrontDesk,
            ["banquet"] = PermissionFeature.HotelBanquet,
            ["notifications"] = PermissionFeature.HotelFrontDesk,
            // Billing + reports are front-desk work on a stay
            ["folios"] = PermissionFeature.HotelFrontDesk,
            ["reports"] = PermissionFeature.HotelFrontDesk,
        };

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;

        // Only hotel routes are governed by this attribute; anything else
        // (a mis-attributed controller) must not silently deny.
        var segments = (http.Request.Path.Value ?? string.Empty)
            .Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 3 ||
            !segments[0].Equals("api", StringComparison.OrdinalIgnoreCase) ||
            !segments[1].Equals("hotel", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!HotelRouteFeatures.TryGetValue(segments[2], out var feature) ||
            !Guid.TryParse(http.User.FindFirst("companyId")?.Value, out var companyId))
        {
            context.Result = Deny();
            return;
        }

        var roleName = http.User.FindFirst(ClaimTypes.Role)?.Value
                       ?? http.User.FindFirst("role")?.Value;
        if (string.IsNullOrWhiteSpace(roleName))
        {
            context.Result = Deny();
            return;
        }

        var db = http.RequestServices.GetService<MasterPosDbContext>();
        if (db is null)
        {
            context.Result = Deny();
            return;
        }

        // Scoped query: the global tenant filter also pins this to the caller's
        // company, so a role name that happens to match another tenant's can
        // never be resolved across companies.
        var roleId = db.Roles.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.Name == roleName)
            .Select(r => r.Id)
            .FirstOrDefault();

        if (roleId == Guid.Empty)
        {
            context.Result = Deny();
            return;
        }

        var permission = db.RolePermissions.AsNoTracking()
            .FirstOrDefault(p => p.RoleId == roleId && p.Feature == feature);

        var action = RequiredAction(http);
        var granted = permission is not null && action switch
        {
            PermissionAction.View => permission.CanView,
            PermissionAction.Create => permission.CanCreate,
            PermissionAction.Edit => permission.CanEdit,
            PermissionAction.Delete => permission.CanDelete,
            PermissionAction.Print => permission.CanPrint,
            PermissionAction.Approve => permission.CanApprove,
            _ => false,
        };

        if (!granted) context.Result = Deny();
    }

    private static ObjectResult Deny() =>
        new(new { message = "You don't have permission to perform this action." })
        {
            StatusCode = StatusCodes.Status403Forbidden,
        };
}

/// <summary>The six columns of the role-permission matrix.</summary>
public enum PermissionAction { View, Create, Edit, Delete, Print, Approve }
