using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Accounting;

namespace MasterPOS.Domain.Sales;

/// <summary>
/// One row per bill/table order — a Trading walk-in sale or a Cafe table
/// order alike. TableId/GuestCount are only populated for Cafe DineIn
/// orders.
/// </summary>
public class Order : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public string OrderNumber { get; set; } = null!;
    public OrderType OrderType { get; set; }
    public Guid? TableId { get; set; }
    public int? GuestCount { get; set; }
    public Guid? CustomerId { get; set; }
    public Guid CashierUserId { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Open;
    public decimal SubTotalAmount { get; set; }
    public decimal DiscountAmount { get; set; }

    /// <summary>Which discount offer produced <see cref="DiscountAmount"/>,
    /// when the offer was auto-applied (or explicitly chosen) — null when the
    /// discount is a plain manual %/Rs entry. Stamped so the POS can tell the
    /// counter staff what offer is on the bill without re-deriving it.</summary>
    public Guid? DiscountOfferId { get; set; }

    /// <summary>Snapshot of the offer name (cheap to render, survives offer
    /// renames and holds its value even if the offer is later deleted).</summary>
    public string? DiscountOfferName { get; set; }

    /// <summary>True once the counter staff has deliberately applied or
    /// cleared a discount themselves; auto-apply of live offers steps aside
    /// for the rest of the bill's life after that.</summary>
    public bool DiscountManagedByUser { get; set; }
    public decimal VatAmount { get; set; }
    public decimal RoundOffAmount { get; set; }
    public decimal GrandTotalAmount { get; set; }
    public string? Note { get; set; }

    /// <summary>Captured when the order is cancelled. Shown in reports and
    /// audits to explain why the table/bill was voided.</summary>
    public string? CancelReason { get; set; }

    /// <summary>The IRD bill kind: "Vat" (TI-…) or "Pan" (SI-…), set when the
    /// bill is closed. Null while the order is still open.</summary>
    public string? BillType { get; set; }

    /// <summary>The POS terminal/register that raised this bill ("Counter 1",
    /// "Bar terminal", …). Null when a terminal wasn't configured.</summary>
    public string? TerminalName { get; set; }

    /// <summary>The issued IRD bill number, e.g. "TI-4-83/84". Assigned
    /// server-side from the BillSerialCounter at close time and null while
    /// the order is still open.</summary>
    public string? BillNo { get; set; }

    /// <summary>Set when the paid bill is returned via a credit note. A bill
    /// can be returned once — the SalesReturn.OrderId unique index enforces
    /// it, and this stamp keeps the bill out of the returnable list.</summary>
    public DateTime? ReturnedAtUtc { get; set; }

    /// <summary>The auto-posted sales journal created at close time — the
    /// credit-note reversal mirrors it line-for-line (Cash/Bank reversed,
    /// Sales Revenue and VAT Payable reversed) so the ledger nets back to
    /// zero when the bill is returned.</summary>
    public Guid? JournalEntryId { get; set; }

    /// <summary>The fiscal year this bill was numbered under — resolved from
    /// the close date against the company's FiscalYears table (so sales and
    /// purchase documents all carry the same uniform "83/84" label). Null for
    /// open orders that have not been numbered yet.</summary>
    public Guid? FiscalYearId { get; set; }

    /// <summary>The IRD business date in Bikram Sambat (Nepali calendar),
    /// "yyyy/MM/dd", stamped at close time — the fiscal date every other
    /// statutory document (Purchase "InvoiceDateBs", SalesReturn
    /// "ReturnDateBs") already carries. Null while the order is still
    /// open.</summary>
    public string? OrderDateBs { get; set; }

    /// <summary>CFBMS — IRD e-billing — outcome for this bill. Null while
    /// never attempted, true when the IRD confirmed it (HTTP 200), false when
    /// the last attempt was rejected. The rejection text is kept in
    /// <see cref="CbmsSyncError"/> (e.g. "100 — invalid username/password")
    /// so the operator can fix the cause and retry from the bill list.</summary>
    public bool? CbmsSynced { get; set; }

    /// <summary>The last CFBMS rejection reason, or the HTTP failure text.
    /// Null once the bill has synced (or when sync is disabled).</summary>
    public string? CbmsSyncError { get; set; }

    /// <summary>When the last sync request was made (successful or not) —
    /// a manual retry stamp, not the sale time.</summary>
    public DateTime? CbmsSyncedAtUtc { get; set; }

    /// <summary>How many times this bill's CFBMS push has failed. Bumped on
    /// every rejection so a flapping endpoint can be spotted in reports.</summary>
    public int CbmsRetryCount { get; set; }

    public DateTime OpenedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAtUtc { get; set; }

    /// <summary>How many times this bill's invoice has been printed (original
    /// at close time + reprints). The copy label on the slip is derived from
    /// this count: 1 = ORIGINAL, N > 1 = "Copy of Original (N-1)".</summary>
    public int InvoicePrintCount { get; set; }

    public Branch Branch { get; set; } = null!;
    public DiningTable? Table { get; set; }
    public Party? Customer { get; set; }
    public JournalEntry? JournalEntry { get; set; }
    public ICollection<OrderLine> Lines { get; set; } = new List<OrderLine>();
    public ICollection<OrderPayment> Payments { get; set; } = new List<OrderPayment>();

    /// <summary>Not mapped — SUM(Payments.Amount), the number the Split
    /// Payment screen calls "Paid".</summary>
    public decimal AmountPaid => Payments.Sum(p => p.Amount);

    /// <summary>Not mapped — the number the Split Payment screen calls
    /// "Remaining"; "Complete &amp; Close Bill" unlocks at exactly zero.</summary>
    public decimal AmountRemaining => GrandTotalAmount - AmountPaid;

    /// <summary>Not mapped — the change to hand back when a Cash tender is
    /// tendered beyond the grand total. Only ever non-zero once the order is
    /// paid; it's the excess of payments over the grand total.</summary>
    public decimal ChangeAmount => GrandTotalAmount > 0 && AmountPaid > GrandTotalAmount
        ? AmountPaid - GrandTotalAmount
        : 0m;
}
