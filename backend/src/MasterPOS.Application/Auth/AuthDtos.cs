namespace MasterPOS.Application.Auth;

/// <summary>
/// Login payload. <paramref name="Org"/> is the company's org code (slug) and
/// is only meaningful in Cloud mode — OnPrem hides the field and sends nothing,
/// so the parameter defaults to null and every existing caller keeps working.
/// </summary>
public record LoginRequest(string Username, string Password, string? Org = null);

public record LoginResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    Guid UserId,
    string FullName,
    string Username,
    Guid CompanyId,
    Guid? DefaultBranchId,
    string RoleName,
    IReadOnlyList<PermissionDto> Permissions,
    RoleBillingPolicyDto Billing,
string CompanyName,
      string BusinessType,
      bool PayrollEnabled,
      bool TdsEnabled,
      bool BillPrintingEnabled,
    bool KitchenDisplayEnabled);

/// <summary>
/// One row of the permission matrix for the caller's role — page-level, sent
/// back on login so the client can show/hide nav and routes without a second
/// call. Module is the UI section grouping; Feature is the page code.
/// </summary>
public record PermissionDto(
    string Module,
    string Feature,
    bool CanView,
    bool CanCreate,
    bool CanEdit,
    bool CanDelete,
    bool CanPrint,
    bool CanApprove);
