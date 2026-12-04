using MasterPOS.Application.Common;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Auth;

public class RoleService : IRoleService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public RoleService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<RoleDto> CreateAsync(UpsertRoleRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new AppException("Role name is required.");
        if (await _db.Roles.AnyAsync(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted && r.Name == request.Name, ct))
            throw new AppException($"A role named '{request.Name}' already exists.");

        var permissions = ValidatePermissions(request);

        var role = new Role { CompanyId = _currentUser.CompanyId, Name = request.Name, IsSystemRole = false };
        foreach (var (feature, dto) in permissions)
            role.Permissions.Add(new RolePermission
            {
                Feature = feature, CanView = dto.CanView, CanCreate = dto.CanCreate,
                CanEdit = dto.CanEdit, CanDelete = dto.CanDelete, CanPrint = dto.CanPrint,
                CanApprove = dto.CanApprove,
            });
        role.BillingPolicy = ToPolicy(request.Billing);

        _db.Roles.Add(role);
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Created", "Auth.Roles", role.Id, $"created role '{role.Name}'", ct);
        return ToDto(await GetOwnedAsync(role.Id, ct));
    }

    public async Task<RoleDto> UpdateAsync(Guid id, UpsertRoleRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new AppException("Role name is required.");

        var role = await GetOwnedAsync(id, ct);

        var duplicate = await _db.Roles.AnyAsync(
            r => r.Id != id && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted && r.Name == request.Name, ct);
        if (duplicate)
            throw new AppException($"A role named '{request.Name}' already exists.");

        var permissions = ValidatePermissions(request);
        var policy = ValidatePolicy(request.Billing);

        role.Name = request.Name;
        _db.RolePermissions.RemoveRange(role.Permissions);
        role.Permissions.Clear();
        foreach (var (feature, dto) in permissions)
            role.Permissions.Add(new RolePermission
            {
                RoleId = role.Id, Feature = feature, CanView = dto.CanView, CanCreate = dto.CanCreate,
                CanEdit = dto.CanEdit, CanDelete = dto.CanDelete, CanPrint = dto.CanPrint,
                CanApprove = dto.CanApprove,
            });
        role.BillingPolicy ??= new RoleBillingPolicy { RoleId = role.Id };
        role.BillingPolicy.MaxDiscountPct = policy.MaxDiscountPct;
        role.BillingPolicy.MaxDiscountAmount = policy.MaxDiscountAmount;
        role.BillingPolicy.AllowCredit = policy.AllowCredit;
        role.BillingPolicy.CreditLimit = policy.CreditLimit;
        role.BillingPolicy.AllowCancelSale = policy.AllowCancelSale;
        role.BillingPolicy.AllowStaffCredit = policy.AllowStaffCredit;
        role.BillingPolicy.AllowFreeItem = policy.AllowFreeItem;

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Updated", "Auth.Roles", role.Id, $"updated role '{role.Name}'", ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var role = await GetOwnedAsync(id, ct);
        if (role.IsSystemRole)
            throw new AppException($"'{role.Name}' is a system role and can't be deleted.");
        if (await _db.Users.AnyAsync(u => u.RoleId == id && !u.IsDeleted, ct))
            throw new AppException($"'{role.Name}' still has users assigned to it — reassign them first.");

        role.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Deleted", "Auth.Roles", role.Id, $"deleted role '{role.Name}'", ct);
    }

    public async Task<RoleDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<RoleDto>> ListAsync(CancellationToken ct = default)
    {
        // Self-heal: pre-existing companies (created before the Waiter and
        // Cashier defaults existed) pick them up the first time the roles
        // page is opened. No-op once they exist.
        await DefaultRolesService.EnsureDefaultRolesAsync(_db, _currentUser.CompanyId, ct);

        var roles = await _db.Roles
            .Include(r => r.Permissions)
            .Include(r => r.BillingPolicy)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted)
            .OrderBy(r => r.Name)
            .ToListAsync(ct);
        return roles.Select(ToDto).ToList();
    }

    private static List<(PermissionFeature Feature, RolePermissionInput Dto)> ValidatePermissions(UpsertRoleRequest request)
    {
        var parsed = new List<(PermissionFeature, RolePermissionInput)>();
        var seen = new HashSet<PermissionFeature>();
        foreach (var p in request.Permissions)
        {
            if (!Enum.TryParse<PermissionFeature>(p.Feature, ignoreCase: true, out var feature))
                throw new AppException($"Unknown page '{p.Feature}'.");
            if (!seen.Add(feature))
                throw new AppException($"Page '{feature}' was specified more than once.");
            parsed.Add((feature, p));
        }

        var missing = PermissionFeatures.All.Except(seen).ToList();
        if (missing.Count > 0)
            throw new AppException($"Missing permissions for: {string.Join(", ", missing)}.");

        return parsed;
    }

    private static RoleBillingPolicyDto ValidatePolicy(RoleBillingPolicyInput p)
    {
        if (p is null)
            return new RoleBillingPolicyDto(false, false, false, false, null, null, null);
        if (p.MaxDiscountPct is < 0 or > 100)
            throw new AppException("Discount limit % must be between 0 and 100.");
        if (p.MaxDiscountAmount is < 0)
            throw new AppException("Discount limit amount can't be negative.");
        if (p.CreditLimit is < 0)
            throw new AppException("Credit limit can't be negative.");
        if (!p.AllowCredit && p.CreditLimit is not null)
            throw new AppException("A credit limit needs credit sales to be allowed.");
        return new RoleBillingPolicyDto(
            p.AllowCancelSale, p.AllowStaffCredit, p.AllowFreeItem,
            p.AllowCredit, p.CreditLimit, p.MaxDiscountPct, p.MaxDiscountAmount);
    }

    private static RoleBillingPolicy ToPolicy(RoleBillingPolicyInput p)
    {
        var normalized = ValidatePolicy(p);
        return new RoleBillingPolicy
        {
            AllowCancelSale = normalized.AllowCancelSale,
            AllowStaffCredit = normalized.AllowStaffCredit,
            AllowFreeItem = normalized.AllowFreeItem,
            AllowCredit = normalized.AllowCredit,
            CreditLimit = normalized.CreditLimit,
            MaxDiscountPct = normalized.MaxDiscountPct,
            MaxDiscountAmount = normalized.MaxDiscountAmount,
        };
    }

    private async Task<Role> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var role = await _db.Roles
            .Include(r => r.Permissions)
            .Include(r => r.BillingPolicy)
            .SingleOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct);
        return role ?? throw new AppException("Role not found.");
    }

    private static RoleDto ToDto(Role r)
    {
        var policy = r.BillingPolicy;
        var billing = new RoleBillingPolicyDto(
            policy?.AllowCancelSale ?? false,
            policy?.AllowStaffCredit ?? false,
            policy?.AllowFreeItem ?? false,
            policy?.AllowCredit ?? false,
            policy?.CreditLimit,
            policy?.MaxDiscountPct,
            policy?.MaxDiscountAmount);
        return new RoleDto(
            r.Id, r.Name, r.IsSystemRole,
            r.Permissions.OrderBy(p => PermissionFeatures.ModuleFor(p.Feature)).ThenBy(p => (int)p.Feature)
                .Select(p => new RolePermissionDto(
                    PermissionFeatures.ModuleFor(p.Feature), p.Feature.ToString(),
                    p.CanView, p.CanCreate, p.CanEdit, p.CanDelete, p.CanPrint, p.CanApprove))
                .ToList(),
            billing);
    }
}