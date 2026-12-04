using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Sales;

/// <summary>
/// Per-company, per-sequence, per-fiscal-year running counter for the IRD bill
/// serials (TI for VAT bills, SI for small/PAN bills, PI/DN/ST/SA/OS for the
/// purchase &amp; inventory documents). Each sequence advances its own number on
/// top of its fiscal year's counter, so serials reset to 1 whenever a new
/// fiscal year becomes active — mirroring the way the tax office expects
/// invoices to be numbered per fiscal year without gaps.
/// </summary>
public class BillSerialCounter : CompanyOwnedEntity
{
    /// <summary>The sequence key — "TI", "SI", "PI", "DN", "ST", "SA" or "OS"
    /// (matches the document-number prefix).</summary>
    public string Key { get; set; } = null!;

    /// <summary>The highest serial number already issued for this sequence
    /// within <see cref="FiscalYearId"/>'s period.</summary>
    public int LastSerial { get; set; }

    /// <summary>The fiscal year this counter's serials belong to. Together with
    /// the Key this forms the unique identity; a new year gets its own counter
    /// starting from zero.</summary>
    public Guid FiscalYearId { get; set; }
}
