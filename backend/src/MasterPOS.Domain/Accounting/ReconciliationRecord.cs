using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Accounting;

/// <summary>
/// A saved bank or party reconciliation statement: the entered statement/
/// party balance, adjustments and the balances that were on the screen when
/// it was saved, kept as a snapshot so the saved history stays meaningful
/// even when later journal postings change the live books.
/// </summary>
public class ReconciliationRecord : CompanyOwnedEntity
{
    /// <summary>"Bank" or "Party" — what kind of statement was saved.</summary>
    public string Kind { get; set; } = "Bank";

    public DateOnly AsOfDate { get; set; }

    /// <summary>Bank account id, or party id. Null = "all bank accounts".</summary>
    public Guid? RefId { get; set; }

    /// <summary>Human-readable name of the bank account or party at save time.</summary>
    public string? RefName { get; set; }

    public decimal BookBalance { get; set; }
    public decimal DepositsInTransit { get; set; }
    public decimal OutstandingIssued { get; set; }
    public decimal ClosingBalance { get; set; }
    public decimal Adjustments { get; set; }
    public decimal EnteredBalance { get; set; }
    public bool IsReconciled { get; set; }
}