using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Sales;

/// <summary>
/// The branch-wide business-day close ("Day End" on the billing floor). One
/// row per (Company, Branch, BusinessDate) — ending the day blocks any new
/// sales/returns/payouts for that business date until the day is reopened.
/// The totals are snapshotted at close; a reopened day clears the row (the
/// audit log keeps the reopen trail).
/// </summary>
public class BusinessDay : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateTime ClosedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? ClosedByUserId { get; set; }

    // ---- Z-report style snapshot of the whole business day ----
    public decimal CashCollected { get; set; }
    public decimal CardCollected { get; set; }
    public decimal OtherCollected { get; set; }
    public decimal RefundCash { get; set; }
    public decimal PayoutTotal { get; set; }

    /// <summary>Ledger-derived expected cash across the branch's terminals
    /// (per-terminal expected, summed at close).</summary>
    public decimal ExpectedCashTotal { get; set; }

    /// <summary>The operator's physical count of the branch's combined cash.</summary>
    public decimal DeclaredCashTotal { get; set; }

    public decimal VarianceTotal { get; set; }
    public string? Notes { get; set; }
}