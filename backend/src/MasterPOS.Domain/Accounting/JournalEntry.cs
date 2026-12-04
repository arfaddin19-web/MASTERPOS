using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Accounting;

public class JournalEntry : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public string JournalNumber { get; set; } = null!;
    public DateOnly EntryDate { get; set; }
    public string? Narration { get; set; }
    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;

    /// <summary>When this posted entry is voided, points at the posted reversal
    /// journal that mirrors the lines so the ledger nets back to zero.</summary>
    public Guid? ReversalEntryId { get; set; }

    /// <summary>The kind of source document that produced this entry
    /// (<see cref="VoucherTypes"/>), e.g. Sales / Receipt / Journal. Null on
    /// rows created before this column existed.</summary>
    public string? VoucherType { get; set; }

    /// <summary>The originating document's own number (e.g. a sales bill
    /// number or a PV-/RV- voucher) so the Ledger Report can show the source
    /// reference instead of the internal JE- posting number. Null for entries
    /// with no source document (payroll, advances, cheque movements).</summary>
    public string? SourceDocumentNumber { get; set; }

    public Branch Branch { get; set; } = null!;
    public ICollection<JournalEntryLine> Lines { get; set; } = new List<JournalEntryLine>();
}
