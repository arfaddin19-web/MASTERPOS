using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Core;

/// <summary>
/// One stated fiscal (financial) year period per company. Every numbered
/// document — sales bills (TI/SI), purchase invoices (PI), purchase returns
/// (DN), stock transfers (ST), stock adjustments (SA) and opening stock
/// vouchers (OS) — resolves its IRD serial against the fiscal year that
/// contains its document date, so all transaction numbers share the same
/// "83/84"-style label and each year's serials start from 1.
/// </summary>
public class FiscalYear : CompanyOwnedEntity
{
    /// <summary>The two-digit B.S. label stamped on document numbers, e.g.
    /// "83/84" for B.S. 2083-2084 (≈ 17 July 2026 → 16 July 2027).</summary>
    public string Label { get; set; } = null!;

    /// <summary>First calendar day of the period (inclusive), e.g. 2026-07-17.</summary>
    public DateOnly StartDate { get; set; }

    /// <summary>Last calendar day of the period (inclusive), e.g. 2027-07-16.</summary>
    public DateOnly EndDate { get; set; }

    /// <summary>Explicit "this is the active year" override used only when a
    /// document date falls outside every stored period. Date-range matching
    /// is authoritative whenever it succeeds, so back-dated documents always
    /// resolve to the year their date belongs to.</summary>
    public bool IsCurrent { get; set; }
}