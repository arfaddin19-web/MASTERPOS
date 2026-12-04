using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Purchase;

/// <summary>Its own document type — not a negative invoice — so it prints
/// and reports as a distinct transaction, matching the "Purchase Return"
/// tab in the design.</summary>
public class PurchaseReturn : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public string ReturnNumber { get; set; } = null!;
    public Guid? OriginalPurchaseInvoiceId { get; set; }
    public Guid SupplierId { get; set; }
    public DateOnly ReturnDate { get; set; }

    /// <summary>The Nepali (Bikram Sambat) date recorded on the document as
    /// "yyyy/MM/dd". Both calendars are stored so the printed return carries
    /// exactly the date the entry was made under.</summary>
    public string? ReturnDateBs { get; set; }

    /// <summary>VAT or PAN bill — "Vat" shows the VAT line and defaults line VAT
    /// to 13%, "Pan" omits it. Mirrors the purchase bill type.</summary>
    public string BillType { get; set; } = "Vat";

    /// <summary>Trading / NonTrading / Mixed — mirrors the kind of the
    /// referenced purchase invoice at the moment the return is created.</summary>
    public PurchaseInvoiceMode Mode { get; set; } = PurchaseInvoiceMode.Trading;

    /// <summary>Whole-bill discount — applied on top of every line's own discount,
    /// before VAT. Type is "Rate" or "Amount"; Value is the percent or sum.</summary>
    public string DiscountType { get; set; } = "Amount";
    public decimal DiscountValue { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public decimal SubTotalAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal RoundOffAmount { get; set; }
    public decimal GrandTotalAmount { get; set; }
    public string? Narration { get; set; }

    /// <summary>The immediate-post journal entry raised when this return was
    /// posted (or last re-posted): Dr Sundry Creditors, Cr Stock in Hand (or
    /// Cost of Goods Sold for a Consumable line) and Input VAT. Editing a
    /// Posted return reverses that entry and its stock movements before
    /// re-posting, exactly like the invoice flow.</summary>
    public Guid? JournalEntryId { get; set; }

    /// <summary>The fiscal year this return was numbered under — resolved from
    /// the return date against the company's FiscalYears table.</summary>
    public Guid? FiscalYearId { get; set; }

    public Branch Branch { get; set; } = null!;
    public PurchaseInvoice? OriginalPurchaseInvoice { get; set; }
    public Party Supplier { get; set; } = null!;
    public ICollection<PurchaseReturnLine> Lines { get; set; } = new List<PurchaseReturnLine>();
}
