namespace MasterPOS.Domain.Accounting;

/// <summary>Labels the source document behind a <see cref="JournalEntry"/> so
/// the Ledger Report can show a Voucher Type alongside the source reference.
/// Stored as the readable NVARCHAR value on JournalEntries.VoucherType; the
/// frontend maps DebitNote/CreditNote to "Debit Note"/"Credit Note" for
/// display. Manual entries use Journal and an internal JE- number; auto
/// postings carry their originating document number and the matching type.</summary>
public static class VoucherTypes
{
    public const string Journal = "Journal";
    public const string Sales = "Sales";
    public const string Purchase = "Purchase";
    public const string Receipt = "Receipt";
    public const string Payment = "Payment";
    public const string Payout = "Payout";
    public const string DebitNote = "DebitNote";
    public const string CreditNote = "CreditNote";
    public const string Payroll = "Payroll";
    public const string Advance = "Advance";
    public const string Cheque = "Cheque";
    public const string Reversal = "Reversal";

    /// <summary>Tally F6 — a transfer between two of the company's own asset
    /// ledgers (Cash ↔ Bank). Same journal machinery as everything else, just
    /// labelled so the register and Day Book name it.</summary>
    public const string Contra = "Contra";
}
