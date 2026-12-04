using MasterPOS.Application.Common;
using MasterPOS.Domain.Auth;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Auth;

public class AuthService : IAuthService
{
    private readonly MasterPosDbContext _db;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly ITenantResolver _tenantResolver;

    public AuthService(
        MasterPosDbContext db,
        IPasswordHasher<User> passwordHasher,
        ITokenService tokenService,
        ITenantResolver tenantResolver)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _tenantResolver = tenantResolver;
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest request, string? host, CancellationToken ct = default)
    {
        // WHICH COMPANY? — answered first, exactly once (roadmap §4.5).
        // OnPrem resolves null (single company, original username-only
        // lookup, byte-for-byte); Cloud resolves from the request HOST
        // first (branded subdomain — the client never types an org code)
        // and falls back to the org code, returning its CompanyId so two
        // tenants can both own an "admin" user (§4.6: the
        // (CompanyId, Username) unique index always allowed it — only this
        // lookup was wrong).
        var companyId = await _tenantResolver.ResolveAsync(request.Org, host, ct);

        var userQuery = _db.Users
            // IgnoreQueryFilters (sanctioned escape hatch, roadmap Phase 1):
            // login must NOT be pre-scoped by whatever token happens to be on
            // the request — resolving the tenant is this method's whole job.
            // A stale company-A token attached to a company-B login would
            // otherwise intersect the Where below to zero rows and report
            // "wrong password" for a correct one. Anonymous logins (the normal
            // case) are unaffected: the filter is unscoped there anyway.
            .IgnoreQueryFilters()
            .Include(u => u.Role).ThenInclude(r => r.Permissions)
            .Include(u => u.Role).ThenInclude(r => r.BillingPolicy)
            .Where(u => u.Username == request.Username && !u.IsDeleted);

        // Scoped in Cloud mode; in OnPrem companyId is null and this is the
        // original unscoped query. NOTE: login runs ANONYMOUS (no token yet),
        // so the global tenant filter is unscoped here and never fights this
        // Where clause.
        if (companyId is not null)
            userQuery = userQuery.Where(u => u.CompanyId == companyId.Value);

        var user = await userQuery.SingleOrDefaultAsync(ct);

        // Same rejection message whether the username doesn't exist, the
        // account is deactivated, or the password is wrong — never reveal
        // which one it was.
        if (user is null || !user.IsActive)
            throw new AppException("Invalid username or password.");

        var verifyResult = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verifyResult == PasswordVerificationResult.Failed)
            throw new AppException("Invalid username or password.");

        user.LastLoginAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        // Backfill the Dashboard page permission for roles created before that
        // page existed (no-op once every role has a row) so an owner's first
        // login on the new build doesn't lock them out of the landing page.
        await DefaultRolesService.EnsureDashboardPermissionsAsync(_db, user.CompanyId, ct);
        await DefaultRolesService.EnsureHotelPermissionsAsync(_db, user.CompanyId, ct);
        await DefaultRolesService.EnsureStockSettlementPermissionsAsync(_db, user.CompanyId, ct);
        await DefaultRolesService.EnsureAppointmentPermissionsAsync(_db, user.CompanyId, ct);

        var (token, expiresAtUtc) = _tokenService.CreateAccessToken(user, user.Role.Name);

        var rolePermissions = await _db.RolePermissions
            .Where(p => p.RoleId == user.RoleId)
            .ToListAsync(ct);

        var permissions = rolePermissions
            .Select(p => new PermissionDto(
                PermissionFeatures.ModuleFor(p.Feature), p.Feature.ToString(),
                p.CanView, p.CanCreate, p.CanEdit, p.CanDelete, p.CanPrint, p.CanApprove))
            .ToList();

        var policy = user.Role.BillingPolicy;
        var billing = new RoleBillingPolicyDto(
            policy?.AllowCancelSale ?? false,
            policy?.AllowStaffCredit ?? false,
            policy?.AllowFreeItem ?? false,
            policy?.AllowCredit ?? false,
            policy?.CreditLimit,
            policy?.MaxDiscountPct,
            policy?.MaxDiscountAmount);

        // Company profile rides on login so the client knows right away
        // whether Payroll / TDS / Bill Printing are on and whether this is a
        // Cafe or Trading business — the module-to-visibility switches the
        // Initial Setup wizard captures and Settings → Business Profile edits.
        var company = await _db.Companies
            .SingleOrDefaultAsync(c => c.Id == user.CompanyId, ct)
            ?? throw new AppException("This account's company profile is missing.");

        return new LoginResponse(
            token,
            expiresAtUtc,
            user.Id,
            user.FullName,
            user.Username,
            user.CompanyId,
            user.DefaultBranchId,
            user.Role.Name,
            permissions,
            billing,
            company.Name,
            company.BusinessType.ToString(),
            company.PayrollEnabled,
            company.TdsEnabled,
            company.BillPrintingEnabled,
            company.KitchenDisplayEnabled);
    }
}
