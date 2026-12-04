using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Masters;

/// <summary>
/// A POS register/cashier station (Counter 1, Bar terminal, …). Sessions,
/// bills, payouts and refunds all carry a terminal name and Day End
/// reconciles on it — so terminals live here as a real master list instead of
/// free text. A cashier picks theirs from the POS header and every stamp
/// carries the same, exact, validated name; sessions can only open on a known,
/// active terminal.
/// </summary>
public class Terminal : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;

    public Branch Branch { get; set; } = null!;
}