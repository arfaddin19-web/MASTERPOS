using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Accounting;

namespace MasterPOS.Domain.Sales;

/// <summary>
/// A credit note posted against a paid sales bill (full-bill return). The
/// number is "CN-&lt;serial&gt;-&lt;fiscal-year label&gt;" with ONE shared
/// serial sequence across both bill kinds — unlike the SI/TI split, a credit
/// note never carries a separate PAN/VAT series. The reason is mandatory, the
/// returned lines are snapshotted onto SalesReturnLine, customer refunds equal
/// the bill's grand total, and posting it moves the sold quantities back into
/// stock (StockLedgerEntry with ReferenceType.SalesReturn).
/// </summary>
public class SalesReturn : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public string CreditNoteNumber { get; set; } = null!;
    public Guid OrderId { get; set; }
    public DateOnly ReturnDate { get; set; }
    public string? ReturnDateBs { get; set; }

    /// <summary>CFBMS — IRD e-billing — outcome for this credit note (the
    /// /api/billreturn push). Null while never attempted, true on HTTP 200,
    /// false when the last attempt was rejected. Bills and credit notes get
    /// separate pushes, so each keeps its own status.</summary>
    public bool? CbmsSynced { get; set; }
    public string? CbmsSyncError { get; set; }
    public DateTime? CbmsSyncedAtUtc { get; set; }
    public int CbmsRetryCount { get; set; }

    /// <summary>Compulsory — the slip and the audit trail both print it.</summary>
    public string Reason { get; set; } = null!;

    /// <summary>Snapshot of the original bill's kind ("Vat"/"Pan") and number,
    /// so the credit note stays legible even if the bill is ever hard-deleted.</summary>
    public string BillType { get; set; } = null!;
    public string OriginalBillNo { get; set; } = null!;
    public string? CustomerName { get; set; }

    /// <summary>Snapshot of the customer's phone/address/registration number at
    /// return time — mirrors the bill slip's customer block on the credit note.</summary>
    public string? CustomerAddress { get; set; }
    public string? CustomerPhone { get; set; }
    public string? CustomerVatOrPanNumber { get; set; }
    public string? TerminalName { get; set; }

    public decimal SubTotalAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal RoundOffAmount { get; set; }
    public decimal GrandTotalAmount { get; set; }

    /// <summary>Fiscal year the credit note was numbered under.</summary>
    public Guid? FiscalYearId { get; set; }

    /// <summary>The auto-posted reversal journal that mirrors the bill's
    /// sales journal (refund paid, Sales Revenue and VAT Payable reversed)
    /// — posted in the same transaction as the credit note.</summary>
    public Guid? JournalEntryId { get; set; }

    /// <summary>Total credit-note prints, original + reprints — the reprint
    /// slip's "Copy of Invoice (n)" label derives from this (n = count − 1),
    /// mirroring Order.InvoicePrintCount on bills.</summary>
    public int PrintCount { get; set; }

    public DateTime ReturnedAtUtc { get; set; } = DateTime.UtcNow;

    public Order Order { get; set; } = null!;
    public JournalEntry? JournalEntry { get; set; }
    public ICollection<SalesReturnLine> Lines { get; set; } = new List<SalesReturnLine>();
}