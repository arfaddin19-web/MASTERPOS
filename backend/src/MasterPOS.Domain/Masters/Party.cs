using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Masters;

/// <summary>
/// Unifies "Party Master" and "Customer Master" from the design —
/// PartyType says which the record is; the loyalty fields are only
/// meaningful (and only shown by the app) when PartyType includes
/// Customer.
/// </summary>
public class Party : CompanyOwnedEntity
{
    /// <summary>Branch this party belongs to — customers and suppliers are
    /// per branch, so branch B never posts against branch A's debtors. NULL
    /// means shared. Stamped centrally on insert by SaveChanges.</summary>
    public Guid? BranchId { get; set; }

    public PartyType PartyType { get; set; }
    public string Name { get; set; } = null!;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? VatOrPanNumber { get; set; }
    public decimal OpeningBalanceAmount { get; set; }
    public BalanceType OpeningBalanceType { get; set; } = BalanceType.Dr;
    public decimal? CreditLimit { get; set; }
    public bool IsMember { get; set; }
    /// <summary>Membership grade — Platinum / Gold / Silver. Null means the
    /// party isn't a member or hasn't been graded. Each grade maps to a
    /// loyalty-points earning rate applied at sale time.</summary>
    public string? Grade { get; set; }
    public decimal LoyaltyPoints { get; set; }
    public bool IsActive { get; set; } = true;
}
