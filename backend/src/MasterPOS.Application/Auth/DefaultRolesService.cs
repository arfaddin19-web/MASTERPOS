using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Auth;

/// <summary>
/// Seeds the two standard cafe roles — Waiter and Cashier — that the
/// frontend role separation depends on. A Waiter works the floor on a phone
/// (Order feature only: punch orders, transfer/merge/split/cancel), while a
/// Cashier runs the counter (Dashboard + Order + Billing: everything a waiter
/// can do plus bill settlement and the sales summary landing page).
/// Idempotent: a company that already has either role
/// (fresh setup, or an admin-created/customized copy) is left untouched.
/// Called from SetupService for new companies, lazily from
/// RoleService.ListAsync so existing companies self-heal on first roles
/// visit, and from AuthService.LoginAsync so a pre-existing owner gets the new
/// Dashboard page from their first login on the new build (see
/// EnsureDashboardPermissionsAsync). Register controls sit on the
/// RoleBillingPolicy — both roles start
/// locked down aside from cancel-sale, which the waiter needs to void an
/// order and the cashier to refund a bill.
/// </summary>
public static class DefaultRolesService
{
    public static async Task EnsureDefaultRolesAsync(MasterPosDbContext db, Guid companyId, CancellationToken ct = default)
    {
        var defaultNames = new[] { "Waiter", "Cashier" };
        var existing = await db.Roles
            .Where(r => r.CompanyId == companyId && !r.IsDeleted && defaultNames.Contains(r.Name))
            .Select(r => r.Name)
            .ToListAsync(ct);

        if (!existing.Contains("Waiter"))
            await db.Roles.AddAsync(BuildRole(companyId, "Waiter", new[] { PermissionFeature.Order }), ct);
        if (!existing.Contains("Cashier"))
            await db.Roles.AddAsync(BuildRole(companyId, "Cashier", new[] { PermissionFeature.Dashboard, PermissionFeature.Order, PermissionFeature.Billing }), ct);

        await db.SaveChangesAsync(ct);

        await EnsureDashboardPermissionsAsync(db, companyId, ct);
        await EnsureHotelPermissionsAsync(db, companyId, ct);
        await EnsureStockSettlementPermissionsAsync(db, companyId, ct);
        await EnsureAppointmentPermissionsAsync(db, companyId, ct);
        await EnsureOpeningBalancePermissionsAsync(db, companyId, ct);
    }

    /// <summary>The Accounts → Opening Balance page was added after existing
    /// companies already had their roles, so no role has a row for it and the
    /// nav link stays hidden. Grant it to the Admin role and to any role that
    /// can already see an Accounts page (whoever is allowed to post vouchers);
    /// every other role gets an explicit no-access row so the matrix
    /// round-trip (which demands every feature present) stays complete.</summary>
    public static async Task EnsureOpeningBalancePermissionsAsync(MasterPosDbContext db, Guid companyId, CancellationToken ct = default)
    {
        var accounts = new[]
        {
            PermissionFeature.AccountLedger, PermissionFeature.AccountSubLedger,
            PermissionFeature.AccountGroup, PermissionFeature.JournalVoucher,
            PermissionFeature.PaymentVoucher, PermissionFeature.ReceiptVoucher,
            PermissionFeature.BalanceConfirmation,
        };

        var roles = await db.Roles
            .Include(r => r.Permissions)
            .Where(r => r.CompanyId == companyId && !r.IsDeleted)
            .ToListAsync(ct);

        var changed = false;
        foreach (var role in roles)
        {
            if (role.Permissions.Any(p => p.Feature == PermissionFeature.OpeningBalance))
                continue;

            var grant = role.Name is "Admin"
                || role.Permissions.Any(p => p.CanView && accounts.Contains(p.Feature));

            role.Permissions.Add(new RolePermission
            {
                Feature = PermissionFeature.OpeningBalance,
                CanView = grant,
                CanCreate = grant,
                CanEdit = grant,
                CanDelete = grant,
                CanPrint = grant,
                CanApprove = grant,
            });
            changed = true;
        }

        if (changed)
            await db.SaveChangesAsync(ct);
    }

    /// <summary>The Stock Settlement page was added after existing companies
    /// already had their roles, so no role has a row for it and the nav link
    /// stays hidden. Mirror the Stock Adjustment rights: any role that can
    /// already view Stock Adjustment gets the same flags on Stock Settlement
    /// (they are the same kind of back-office inventory write-off).</summary>
    public static async Task EnsureStockSettlementPermissionsAsync(MasterPosDbContext db, Guid companyId, CancellationToken ct = default)
    {
        var roles = await db.Roles
            .Include(r => r.Permissions)
            .Where(r => r.CompanyId == companyId && !r.IsDeleted)
            .ToListAsync(ct);

        var changed = false;
        foreach (var role in roles)
        {
            if (role.Permissions.Any(p => p.Feature == PermissionFeature.StockSettlement))
                continue;

            var source = role.Permissions.FirstOrDefault(p => p.Feature == PermissionFeature.StockAdjustment);
            if (source is null || !source.CanView)
                continue;

            role.Permissions.Add(new RolePermission
            {
                Feature = PermissionFeature.StockSettlement,
                CanView = true,
                CanCreate = source.CanCreate,
                CanEdit = source.CanEdit,
                CanDelete = source.CanDelete,
                CanPrint = source.CanPrint,
                CanApprove = source.CanApprove,
            });
            changed = true;
        }

        if (changed)
            await db.SaveChangesAsync(ct);
    }

    /// <summary>The Appointments (barber/salon booking) page was added after
    /// existing companies already had their roles, so no role has a row for
    /// it and the nav link stays hidden. Grant it exactly like the Dashboard
    /// backfill — to the Admin role and to any role that can already see
    /// reports (the owner's back-office roles); every other role gets an
    /// explicit no-access row so the matrix round-trip (which demands every
    /// feature present) stays complete.</summary>
    public static async Task EnsureAppointmentPermissionsAsync(MasterPosDbContext db, Guid companyId, CancellationToken ct = default)
    {
        var backOffice = new[]
        {
            PermissionFeature.Report, PermissionFeature.User, PermissionFeature.Utility,
            PermissionFeature.BusinessSetting, PermissionFeature.AccountLedger,
        };

        var roles = await db.Roles
            .Include(r => r.Permissions)
            .Where(r => r.CompanyId == companyId && !r.IsDeleted)
            .ToListAsync(ct);

        var changed = false;
        foreach (var role in roles)
        {
            if (role.Permissions.Any(p => p.Feature == PermissionFeature.Appointment))
                continue;

            var grant = role.Name is "Admin"
                || role.Permissions.Any(p => p.CanView && backOffice.Contains(p.Feature));

            role.Permissions.Add(new RolePermission
            {
                Feature = PermissionFeature.Appointment,
                CanView = grant,
                CanCreate = grant,
                CanEdit = grant,
                CanDelete = grant,
                CanPrint = grant,
                CanApprove = grant,
            });
            changed = true;
        }

        if (changed)
            await db.SaveChangesAsync(ct);
    }

    /// <summary>The Dashboard page was added to the permission matrix after
    /// existing companies already had their roles — those roles have no
    /// Dashboard row yet, so their owners would lose the landing page. Grant
    /// it to back-office roles (anything that can already see reports/users/
    /// settings, i.e. owners and managers) and to the named Admin/Cashier
    /// defaults; leave order-only floor roles (Waiter) without it.</summary>
    public static async Task EnsureDashboardPermissionsAsync(MasterPosDbContext db, Guid companyId, CancellationToken ct = default)
    {
        var backOffice = new[]
        {
            PermissionFeature.Report, PermissionFeature.User, PermissionFeature.Utility,
            PermissionFeature.BusinessSetting, PermissionFeature.AccountLedger,
        };

        var roles = await db.Roles
            .Include(r => r.Permissions)
            .Where(r => r.CompanyId == companyId && !r.IsDeleted)
            .ToListAsync(ct);

        var changed = false;
        foreach (var role in roles)
        {
            if (role.Permissions.Any(p => p.Feature == PermissionFeature.Dashboard))
                continue;

            var grant = role.Name is "Admin" or "Cashier"
                || role.Permissions.Any(p => p.CanView && backOffice.Contains(p.Feature));

            role.Permissions.Add(new RolePermission
            {
                Feature = PermissionFeature.Dashboard,
                CanView = grant,
                CanCreate = false,
                CanEdit = false,
                CanDelete = false,
                CanPrint = false,
                CanApprove = false,
            });
            changed = true;
        }

        if (changed)
            await db.SaveChangesAsync(ct);
    }

    /// <summary>The Hotel (HMS) page features were added after existing
    /// companies already had their roles, so an owner's Admin role has no
    /// hotel rows and the Hotel section stays hidden. Grant the full hotel
    /// set to the Admin role so the hotel screens are reachable out of the
    /// box; other roles are left for the operator to grant via Roles.</summary>
    public static async Task EnsureHotelPermissionsAsync(MasterPosDbContext db, Guid companyId, CancellationToken ct = default)
    {
        var hotelFeatures = new[]
        {
            PermissionFeature.HotelRoomType, PermissionFeature.HotelRoom, PermissionFeature.HotelRatePlan,
            PermissionFeature.HotelGuestCategory, PermissionFeature.HotelCurrency, PermissionFeature.HotelCancellationPolicy,
            PermissionFeature.HotelGuest, PermissionFeature.HotelReservation, PermissionFeature.HotelFrontDesk,
            PermissionFeature.HotelHousekeeping, PermissionFeature.HotelNightAudit,
            PermissionFeature.HotelBanquet,
        };

        var admins = await db.Roles
            .Include(r => r.Permissions)
            .Where(r => r.CompanyId == companyId && !r.IsDeleted && r.Name == "Admin")
            .ToListAsync(ct);

        var changed = false;
        foreach (var role in admins)
        {
            foreach (var feature in hotelFeatures)
            {
                if (role.Permissions.Any(p => p.Feature == feature))
                    continue;

                role.Permissions.Add(new RolePermission
                {
                    Feature = feature,
                    CanView = true,
                    CanCreate = true,
                    CanEdit = true,
                    CanDelete = true,
                    CanPrint = true,
                    CanApprove = true,
                });
                changed = true;
            }
        }

        if (changed)
            await db.SaveChangesAsync(ct);
    }

    private static Role BuildRole(Guid companyId, string name, IReadOnlyCollection<PermissionFeature> active)
    {
        // Routes and nav keys off CanView, so everything not in `active`
        // falls below the fold for these roles.
        var role = new Role { CompanyId = companyId, Name = name, IsSystemRole = true };
        foreach (var feature in PermissionFeatures.All)
        {
            var on = active.Contains(feature);
            role.Permissions.Add(new RolePermission
            {
                Feature = feature,
                CanView = on,
                CanCreate = on,
                CanEdit = on,
                CanDelete = on,
                CanPrint = on,
                CanApprove = on,
            });
        }
        role.BillingPolicy = new RoleBillingPolicy { AllowCancelSale = true };
        return role;
    }
}