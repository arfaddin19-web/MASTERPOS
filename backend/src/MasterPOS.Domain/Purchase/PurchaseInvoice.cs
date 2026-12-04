using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Purchase;

public class PurchaseInvoice : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public string InvoiceNumber { get; set; } = null!;
    public Guid SupplierId { get; set; }
    public string? SupplierReferenceNo { get; set; }
    public DateOnly InvoiceDate { get; set; }

    /// <summary>The Nepali (Bikram Sambat) date recorded on the document as
    /// "yyyy/MM/dd" (e.g. "2083/05/12"). Both calendars are stored so the
    /// printed invoice carries exactly the date the entry was made under,
    /// without a derived round-trip on every read.</summary>
    public string? InvoiceDateBs { get; set; }

    /// <summary>VAT or PAN bill — "Vat" shows the VAT line and defaults line VAT
    /// to 13%, "Pan" omits it. Mirrors the sales bill type.</summary>
    public string BillType { get; set; } = "Vat";

    public string? PaymentTerms { get; set; }

/// <summary>Trading lines buy Products; NonTrading lines pay Expense-ledger
    /// accounts; Mixed allows both on one bill (goods + stationery together).</summary>
    public PurchaseInvoiceMode Mode { get; set; } = PurchaseInvoiceMode.Trading;

    /// <summary>Whole-bill discount — applied on top of every line's own discount,
    /// before VAT. Type is "Rate" (a percent of the discounted gross) or "Amount"
    /// (a flat sum); Value is the actual percent figure or rupee amount.</summary>
    public string DiscountType { get; set; } = "Amount";
    public decimal DiscountValue { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public decimal SubTotalAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal RoundOffAmount { get; set; }
    public decimal GrandTotalAmount { get; set; }
    public decimal AmountPaid { get; set; }
    public string? Narration { get; set; }

    /// <summary>Only meaningful while a payment against this invoice is still
    /// outstanding in cheque form; cleared once all recorded cheques have
    /// matured/deposited. Mirrors the details on the recorded cheque payment.</summary>
    public string? ChequeBankName { get; set; }
    public string? ChequeNumber { get; set; }
    public DateOnly? ChequeDate { get; set; }

    /// <summary>The immediate-post journal entry raised when this invoice was
    /// posted (or last re-posted). Editing a Posted invoice reverses that entry
    /// and its stock movements before re-posting, so a re-post never doubles
    /// the books or the inventory.</summary>
    public Guid? JournalEntryId { get; set; }

    /// <summary>The fiscal year this invoice was numbered under — resolved from
    /// the invoice date against the company's FiscalYears table.</summary>
    public Guid? FiscalYearId { get; set; }

    /// <summary>The ledger head this invoice posts to. Required on Non-trading
    /// (and Mixed) invoices; optional on a pure Trading bill, where every line
    /// already carries its own expense/stock account.</summary>
    public Guid? LedgerAccountId { get; set; }

    /// <summary>Optional narrowing of <see cref="LedgerAccountId"/> to one of its
    /// child accounts, so a single head like "Office Expenses" can be reported
    /// split by sub-ledger (Rent / Stationery / Fuel). Null means "post to the
    /// ledger head itself". Must be a child of the ledger when set.</summary>
    public Guid? SubLedgerId { get; set; }

    public Branch Branch { get; set; } = null!;
    public Party Supplier { get; set; } = null!;
    public ChartOfAccount? LedgerAccount { get; set; }
    public ChartOfAccount? SubLedger { get; set; }
    public ICollection<PurchaseInvoiceLine> Lines { get; set; } = new List<PurchaseInvoiceLine>();
}
