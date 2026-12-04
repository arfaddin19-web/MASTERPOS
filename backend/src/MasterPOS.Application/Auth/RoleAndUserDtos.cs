namespace MasterPOS.Application.Auth;

// ---- Roles ----

/// <summary>Module is the UI section the page belongs to (Billing, Masters,
/// Transactions, Reports, Accounts, Workforce, Settings) — derived from the
/// page Feature for grouping in the matrix editor. Feature is the page code
/// itself (mirrors a nav destination 1:1).</summary>
public record RolePermissionDto(
    string Module, string Feature,
    bool CanView, bool CanCreate, bool CanEdit, bool CanDelete, bool CanPrint, bool CanApprove);

/// <summary>Client submits only the page codes + flags; the module grouping
/// is derived server-side from the feature.</summary>
public record RolePermissionInput(
    string Feature,
    bool CanView, bool CanCreate, bool CanEdit, bool CanDelete, bool CanPrint, bool CanApprove);

public record RoleBillingPolicyDto(
    bool AllowCancelSale, bool AllowStaffCredit, bool AllowFreeItem,
    bool AllowCredit, decimal? CreditLimit, decimal? MaxDiscountPct, decimal? MaxDiscountAmount);

public record RoleDto(
    Guid Id, string Name, bool IsSystemRole,
    IReadOnlyList<RolePermissionDto> Permissions, RoleBillingPolicyDto Billing);

/// <summary>Permissions must cover every PermissionFeature exactly once —
/// same exhaustive guarantee the old CK_RolePermissions_Module check gave for
/// modules — so the matrix can never silently miss a page. Billing carries
/// the role's register controls.</summary>
public record UpsertRoleRequest(string Name, IReadOnlyList<RolePermissionInput> Permissions, RoleBillingPolicyInput Billing);

public record RoleBillingPolicyInput(
    bool AllowCancelSale, bool AllowStaffCredit, bool AllowFreeItem,
    bool AllowCredit, decimal? CreditLimit, decimal? MaxDiscountPct, decimal? MaxDiscountAmount);

// ---- Users ----

public record UserDto(
    Guid Id, string FullName, string? Email, string Username,
    Guid RoleId, string RoleName, Guid? DefaultBranchId, string? DefaultBranchName,
    Guid? EmployeeId, bool IsActive, DateTime? LastLoginAtUtc);

public record CreateUserRequest(
    string FullName, string? Email, string Username, string Password,
    Guid RoleId, Guid? DefaultBranchId, Guid? EmployeeId);

public record UpdateUserRequest(
    string FullName, string? Email, Guid RoleId, Guid? DefaultBranchId, Guid? EmployeeId);

public record SetUserActiveRequest(bool IsActive);

public record ResetPasswordRequest(string NewPassword);
