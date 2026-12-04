using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Sales;

/// <summary>
/// One kitchen/bar ticket as it was actually sent for printing — the immutable
/// audit trail behind OrderLine.KotStatus. A ticket belongs to one order and
/// one station: Kitchen produces a KOT, Bar produces a BOT. Reprints add a new
/// ticket with IsReprint = true; nothing is overwritten.
/// </summary>
public class KotTicket : CompanyOwnedEntity
{
    public Guid OrderId { get; set; }
    public string TicketNumber { get; set; } = null!;
    public KotTicketKind Kind { get; set; }
    public KotStation Station { get; set; }
    public bool IsReprint { get; set; }
    public Guid PrintedByUserId { get; set; }
    public DateTime PrintedAtUtc { get; set; } = DateTime.UtcNow;

    public Order Order { get; set; } = null!;
    public List<KotTicketLine> Lines { get; set; } = new();
}

/// <summary>
/// A snapshot of one order line on a ticket. The name/quantity/note are copied
/// at send time so later order edits (or a product rename) never rewrite what
/// the kitchen was actually given. OrderLineId keeps the link for drill-down
/// while it still exists; the snapshot stands alone if it doesn't.
/// </summary>
public class KotTicketLine : CompanyOwnedEntity
{
    public Guid KotTicketId { get; set; }
    public Guid? OrderLineId { get; set; }
    public Guid? ProductId { get; set; }
    public string ItemName { get; set; } = null!;
    public decimal Quantity { get; set; }
    public string? Note { get; set; }

    public KotTicket Ticket { get; set; } = null!;
}
