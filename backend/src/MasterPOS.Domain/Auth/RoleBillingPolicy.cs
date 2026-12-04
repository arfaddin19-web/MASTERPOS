namespace MasterPOS.Domain.Auth;

/// <summary>
/// Register controls that limit what a role can do at the counter. Applied
/// at the POS/billing screen for whoever logs in with this role:
/// MaxDiscountPct / MaxDiscountAmount cap the manual discount a user can
/// give on one bill (whichever is lower, both null = no cap); AllowCredit
/// turns on credit sales for the role with an optional per-bill CreditLimit;
/// AllowCancelSale gates bill cancel/refund/void; AllowStaffCredit gates the
/// employee-dining charge mode; AllowFreeItem gates giving items away at
/// zero price. All null/false = locked down, so a new limited role starts
/// conservative and the admin opens up exactly what the register needs.
/// </summary>
public class RoleBillingPolicy
{
    /// <summary>Owning company (tenant key) — the global query filter scopes
    /// this row; stamped by SaveChanges from the parent Role.</summary>
    public Guid CompanyId { get; set; }

    public Guid RoleId { get; set; }
    public decimal? MaxDiscountPct { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public bool AllowCredit { get; set; }
    public decimal? CreditLimit { get; set; }
    public bool AllowCancelSale { get; set; }
    public bool AllowStaffCredit { get; set; }
    public bool AllowFreeItem { get; set; }

    public Role Role { get; set; } = null!;
}