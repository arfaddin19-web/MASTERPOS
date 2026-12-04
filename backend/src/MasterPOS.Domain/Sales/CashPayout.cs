using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Sales;

/// <summary>
/// A cash payout drawn from the till during the working day ("Payout Entry"
/// on the billing floor) — money taken out of cash for expenses, purchases,
/// petty cash, owner's drawings, etc. Saving one always posts an auto journal
/// (Debit the chosen cash-out account, Credit Cash) in the same transaction,
/// and the record links to it so the register can show where the money went.
/// </summary>
public class CashPayout : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }

    /// <summary>Sequential till payout number "PO-1", "PO-2", … per company —
    /// the number printed/referenced on the payout voucher.</summary>
    public string PayoutNumber { get; set; } = null!;

    /// <summary>The business day the money left the till (the day filter of
    /// the payout register; defaults to the local date of posting).</summary>
    public DateOnly PayoutDate { get; set; }

    public DateTime PayoutDateUtc { get; set; } = DateTime.UtcNow;

    public decimal Amount { get; set; }

    /// <summary>Compulsory free-text purpose — shows on the voucher and the
    /// journal narration ("Cash payout PO-x — &lt;reason&gt;").</summary>
    public string Reason { get; set; } = null!;

    /// <summary>Who actually took the money out (drawn by), free text.</summary>
    public string? ReceivedByName { get; set; }

    public Guid? CashierUserId { get; set; }
    public string? TerminalName { get; set; }

    /// <summary>The Debit side of the payout journal — the operator picks the
    /// cash-out account from the chart of accounts (any live non-group
    /// account), defaulting to a "Cash Out" expense account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The auto-posted journal posted with this payout:
    /// Debit &lt;AccountId&gt;, Credit Cash.</summary>
    public Guid? JournalEntryId { get; set; }

    /// <summary>The mirror journal posted when the payout is voided —
    /// Debit Cash, Credit &lt;AccountId&gt;.</summary>
    public Guid? ReversalEntryId { get; set; }

    public DateTime? VoidedAtUtc { get; set; }

    public ChartOfAccount Account { get; set; } = null!;
}