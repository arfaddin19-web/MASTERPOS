namespace MasterPOS.Application.Sales;

public interface IOrderService
{
    Task<OrderDto> CreateAsync(CreateOrderRequest request, CancellationToken ct = default);
    Task<OrderDto> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Orders still on the floor/counter — everything except Paid and Cancelled.
    /// What the POS screen's table grid and order tabs are built from.</summary>
    Task<IReadOnlyList<OrderDto>> ListOpenAsync(CancellationToken ct = default);

    /// <summary>How many more units of each product can be sold right now, under
    /// EXACTLY the rules <c>CloseBillAsync</c> enforces (same ledger, same
    /// AllowNegativeStock switch, same Recipe/BOM semantics) — so a menu that
    /// shows an item as available can never be contradicted at settle time.
    /// <c>UnitsAvailable</c> is null for things with no stock behind them
    /// (plain Services) or when the company allows negative stock.
    /// The company is a PARAMETER because the website's menu request is
    /// anonymous — <c>ICurrentUserContext</c> would throw there.</summary>
    Task<IReadOnlyDictionary<Guid, StockAvailability>> GetStockAsync(
        Guid companyId, IReadOnlyCollection<Guid> productIds, CancellationToken ct = default);

    Task<OrderDto> AddLineAsync(Guid orderId, AddOrderLineRequest request, CancellationToken ct = default);
    Task<OrderDto> UpdateLineAsync(Guid orderId, Guid lineId, UpdateOrderLineRequest request, CancellationToken ct = default);
    Task<OrderDto> RemoveLineAsync(Guid orderId, Guid lineId, RemoveLineRequest request, CancellationToken ct = default);
    Task<OrderDto> UpdateNoteAsync(Guid orderId, UpdateOrderNoteRequest request, CancellationToken ct = default);

    /// <summary>Applies a saved Discount Offer's current Value/DiscountType —
    /// rejecting one that's inactive or outside its Valid From/To window.</summary>
    Task<OrderDto> ApplyDiscountOfferAsync(Guid orderId, ApplyDiscountOfferRequest request, CancellationToken ct = default);
    /// <summary>An ad-hoc discount not tied to any saved offer — a
    /// manager's one-off override.</summary>
    Task<OrderDto> ApplyManualDiscountAsync(Guid orderId, ApplyManualDiscountRequest request, CancellationToken ct = default);
    Task<OrderDto> ClearDiscountAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Prints (or reprints) the KOT for every station with lines still Pending —
    /// only the lines added since the last print go out, per station.</summary>
    Task<IReadOnlyList<KotPrintResultDto>> PrintKotAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Reprints the full KOT (Sent + Pending lines) for every station —
    /// for the lost-slip / needs-a-copy case, unlike PrintKot which only sends
    /// newly-Pending lines.</summary>
    Task<IReadOnlyList<KotPrintResultDto>> ReprintKotAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>The immutable ticket snapshots sent to the kitchen/bar for this
    /// order, oldest first - each print or reprint is its own ticket.</summary>
    Task<IReadOnlyList<KotTicketDto>> ListKotTicketsAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Open orders that still have in-flight kitchen/bar lines (Sent,
    /// Preparing or Ready) — the live feed the kitchen display screen renders.
    /// <paramref name="station"/> narrows to one station ("Kitchen" / "Bar");
    /// null returns both.</summary>
    Task<IReadOnlyList<KitchenTicketDto>> ListKitchenTicketsAsync(string? station, CancellationToken ct = default);

    /// <summary>The kitchen releases a line (Sent/Preparing → Ready): it's done
    /// and has left the kitchen. From then on the POS can't cancel or reduce it —
    /// RemoveLineAsync / UpdateLineAsync reject it outright. Returns the
    /// refreshed ticket for that station.</summary>
    Task<KitchenTicketDto> ReleaseKitchenLineAsync(Guid orderId, Guid lineId, CancellationToken ct = default);

    /// <summary>Reverses an accidental release (Ready → Sent) so the item goes
    /// back into the prep queue. Still can't be cancelled at the POS until the
    /// kitchen releases it again.</summary>
    Task<KitchenTicketDto> UnreleaseKitchenLineAsync(Guid orderId, Guid lineId, CancellationToken ct = default);

    /// <summary>Records one Split-Payment entry. The bill stays open until
    /// CloseBillAsync is called — even when fully paid.</summary>
    Task<OrderDto> AddPaymentAsync(Guid orderId, AddPaymentRequest request, CancellationToken ct = default);

    /// <summary>Closes a fully-paid order: assigns the IRD bill serial for the
    /// given bill type, deducts stock, posts the sales journal, marks it Paid,
    /// and frees the table.</summary>
    Task<OrderDto> CloseBillAsync(Guid orderId, CloseBillRequest request, CancellationToken ct = default);

    /// <summary>Last issued IRD bill serial per type (SI = Pan, TI = Vat) for
    /// the current fiscal year — 0 when no bill of that type has closed yet.</summary>
    Task<BillSerialStateDto> GetBillSerialStateAsync(CancellationToken ct = default);

    /// <summary>Atomically increments the settled bill's invoice print count
    /// (original at close time + every reprint) and returns the new count the
    /// slip's copy label derives from. Rejects open/unbilled orders.</summary>
    Task<int> RegisterInvoicePrintAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Removes a recorded payment so a split-payment/Tender mis-entry
    /// can be corrected before the bill is saved and closed.</summary>
    Task<OrderDto> RemovePaymentAsync(Guid orderId, Guid paymentId, CancellationToken ct = default);

    /// <summary>Puts an open order on hold — it stays on the floor but is
    /// deferred; it can still take more lines/payments.</summary>
    Task<OrderDto> HoldAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Recalls a held order back to Open (un-holds it) so it returns
    /// to the live floor and resumes accepting items/payment.</summary>
    Task<OrderDto> ResumeAsync(Guid orderId, CancellationToken ct = default);

    Task<OrderDto> CancelAsync(Guid orderId, CancelOrderRequest request, CancellationToken ct = default);

    /// <summary>Background sweep twin of CancelAsync: cancels every draft opened
    /// before the cutoff (Open/OnHold, never PartiallyPaid) applying the SAME two
    /// guards a manual cancel gets -- no payments recorded, no kitchen-released
    /// lines -- plus the table vacate (only when no other live order still sits on
    /// it). Deliberately does NOT read ICurrentUserContext (it throws outside a
    /// request): called from StaleOpenOrderCleanupService's background scope, where
    /// the tenant filter is unscoped, so it sweeps every company's drafts on the
    /// same install-wide schedule (the PrintJobRetentionService stance; see
    /// backend/README "Background services and tenancy"). The AuditTrailInterceptor
    /// records each cancellation with the order's own CompanyId and a null user.</summary>
    Task<StaleDraftSweepResult> CancelStaleDraftsAsync(DateTime openedBeforeUtc, string reason, CancellationToken ct = default);

    /// <summary>Moves an open DineIn order to another (vacant) table.</summary>
    Task<OrderDto> TransferTableAsync(Guid orderId, TransferOrderRequest request, CancellationToken ct = default);

    /// <summary>Combines the source order into the target order and voids the source.</summary>
    Task<OrderDto> MergeAsync(Guid orderId, MergeOrderRequest request, CancellationToken ct = default);

    /// <summary>Moves selected lines into a brand-new order.</summary>
    Task<OrderDto> SplitAsync(Guid orderId, SplitOrderRequest request, CancellationToken ct = default);
}
