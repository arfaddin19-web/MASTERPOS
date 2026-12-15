using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>A master folio — the SHARED GROUP BILL: one named account a
/// family/group/wedding party settles once, covering several room folios
/// (review parked item, decided 12/15/2026: "shared group bill", NOT a
/// per-room running folio).
///
/// The master is deliberately a CONTAINER + aggregate: every member folio
/// keeps its own charges, payments, balance and settle rules — one tender
/// against the master is applied to the members in room order (each folio
/// records its own share, so reports, the city ledger and every existing
/// balance computation stay untouched), and a member whose balance reaches
/// zero settles exactly the way it always did.</summary>
public class MasterFolio : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    public string? CustomerName { get; set; }
    public string? Phone { get; set; }
    public string? Notes { get; set; }
}
