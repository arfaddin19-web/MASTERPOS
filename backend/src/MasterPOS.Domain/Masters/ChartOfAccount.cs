using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Masters;

/// <summary>Backs the Ledger and Final Account reports (Trial Balance,
/// P&amp;L, Balance Sheet).</summary>
public class ChartOfAccount : CompanyOwnedEntity
{
    /// <summary>Branch this ledger belongs to — each branch keeps its own set
    /// of books, so a ledger is created (and cloned) per branch. NULL means
    /// shared across branches. Stamped centrally on insert by SaveChanges.</summary>
    public Guid? BranchId { get; set; }

    public Guid? ParentAccountId { get; set; }
    public string Name { get; set; } = null!;
    public AccountType AccountType { get; set; }
    public bool IsSystemAccount { get; set; }
    public bool IsGroup { get; set; }

    public ChartOfAccount? ParentAccount { get; set; }
}
