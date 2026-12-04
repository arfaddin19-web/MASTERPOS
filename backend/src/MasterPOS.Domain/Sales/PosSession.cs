using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Sales;

/// <summary>
/// A cashier's shift on one POS terminal — opened with a drawer float, closed
/// with a physical cash count. Expected cash at close is always recomputed from
/// the ledger (float + net cash collected − cash refunds − till payouts for the
/// terminal during the session window), so the "variance" is DeclaredCash −
/// ExpectedCash then and there. One terminal can hold at most one open session.
/// </summary>
public class PosSession : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }

    /// <summary>Register label ("Counter 1", "Bar terminal", …).</summary>
    public string TerminalName { get; set; } = null!;

    public Guid? CashierUserId { get; set; }
    public Guid? OpenedByUserId { get; set; }

    /// <summary>The starting cash counted into the drawer at open.</summary>
    public decimal FloatAmount { get; set; }

    /// <summary>When the session opened — the tally window starts here.</summary>
    public DateTime OpenedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ClosedAtUtc { get; set; }
    public Guid? ClosedByUserId { get; set; }

    // ---- Snapshot written at close (the drawer audit record) ----
    /// <summary>Net cash taken in across paid bills (Cash payments minus
    /// the change handed back), for this terminal within the window.</summary>
    public decimal CashCollected { get; set; }

    public decimal CardCollected { get; set; }
    public decimal OtherCollected { get; set; }

    /// <summary>Cash refunded to customers via credit notes in the window.</summary>
    public decimal RefundCash { get; set; }

    /// <summary>Non-voided till payouts drawn in the window.</summary>
    public decimal PayoutTotal { get; set; }

    /// <summary>Float + CashCollected − RefundCash − PayoutTotal.</summary>
    public decimal ExpectedCash { get; set; }

    /// <summary>The cashier's physical count at close.</summary>
    public decimal? DeclaredCash { get; set; }

    /// <summary>DeclaredCash − ExpectedCash (negative = drawer short).</summary>
    public decimal Variance { get; set; }

    public string? ClosingNote { get; set; }
}