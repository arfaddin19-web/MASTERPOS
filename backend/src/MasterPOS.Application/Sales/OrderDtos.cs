namespace MasterPOS.Application.Sales;

/// <param name="OrderType">Enum member name: "DineIn", "Takeaway", "Delivery", or "Counter".</param>
/// <param name="Note">Optional remark for the whole bill/table (e.g. "extra spicy, no onion").</param>
/// <param name="TerminalName">The POS terminal/register that raised this bill.</param>
public record CreateOrderRequest(string OrderType, Guid? TableId, int? GuestCount, Guid? CustomerId, string? Note = null, string? TerminalName = null);

public record OrderLineDto(
    Guid Id, Guid ProductId, string ProductName, decimal Quantity, decimal UnitPrice,
    string? Note, string? KotStation, string KotStatus, decimal LineTotalAmount,
    string? CancelReason = null, string? UnitName = null, bool IsVatApplicable = true);

/// <summary>Current IRD bill-serial counters (the last serial issued per type)
/// for the company's current fiscal year. The POS previews the next number
/// from these so the on-screen bill number always matches what close prints.</summary>
public record BillSerialStateDto(int PanLastSerial, int VatLastSerial, string FiscalYearLabel);

public record OrderPaymentDto(Guid Id, decimal Amount, string PaymentMode, string? PaidByLabel, DateTime PaidAtUtc,
    string? ChequeBankName, string? ChequeNumber, DateOnly? ChequeDate, Guid? EmployeeId = null);

public record OrderDto(
    Guid Id, string OrderNumber, string OrderType, Guid? TableId, string? TableNumber, int? GuestCount,
    Guid? CustomerId, string? CustomerName, string Status,
    decimal SubTotalAmount, decimal DiscountAmount, decimal VatAmount, decimal RoundOffAmount, decimal GrandTotalAmount,
    decimal AmountPaid, decimal AmountRemaining, decimal ChangeAmount, string? Note, string? CancelReason = null,
    string? BillType = null, string? BillNo = null, string? TerminalName = null,
    DateTime OpenedAtUtc = default, DateTime? ClosedAtUtc = null, string? OrderDateBs = null,
    int InvoicePrintCount = 0,
    bool? CbmsSynced = null, string? CbmsSyncError = null,
    IReadOnlyList<OrderLineDto>? Lines = null, IReadOnlyList<OrderPaymentDto>? Payments = null,
    Guid? DiscountOfferId = null, string? DiscountOfferName = null);

/// <param name="UnitPrice">Defaults to the product's shelf price when null.
/// The ONLY caller that passes a value is the website's delivery-charge line,
/// whose amount comes from the shop's own delivery areas (computed server-side
/// from the zone the customer picked — never from the request body).</param>
public record AddOrderLineRequest(Guid ProductId, decimal Quantity, string? Note, decimal? UnitPrice = null);

/// <summary>Stock answer for one product: how many MORE units can be sold.
/// <paramref name="UnitsAvailable"/> is null when nothing is tracked behind
/// the item (a plain Service, or a company that allows negative stock) — such
/// items are always available.</summary>
public record StockAvailability(bool Available, decimal? UnitsAvailable);

/// <param name="Reason">Optional cancel reason — set when this update reduces a
/// line's quantity (a partial-item cancellation), mirroring RemoveLineRequest so
/// the audit trail on OrderLine.CancelReason is complete.</param>
public record UpdateOrderLineRequest(decimal Quantity, string? Note, string? Reason = null);

/// <summary>Updates the whole-bill remark (the note printed on the customer
/// copy / KOT header), distinct from the per-line note.</summary>
public record UpdateOrderNoteRequest(string? Note);

/// <summary>Transfers an open DineIn order to another table.</summary>
public record TransferOrderRequest(Guid ToTableId);

/// <summary>Merges a source order into a target order — the source's lines
/// move to the target, the source is voided, and the target's totals
/// recalc. Both must be open and unpayed.</summary>
public record MergeOrderRequest(Guid SourceOrderId);

/// <summary>One line + the quantity of it that moves into the split order.
/// A quantity equal to the line's full amount still moves the whole line
/// (just like the old all-or-nothing split); a smaller quantity splits
/// that many units out and leaves the rest punched on the original.</summary>
public record SplitOrderLineMove(Guid LineId, decimal Quantity);

/// <summary>
/// Splits a quantity out of an order into a brand-new order. The new
/// order keeps the same branch/table, gets its own order number, and the
/// original order keeps whatever is left of the selected lines.
/// </summary>
public record SplitOrderRequest(IReadOnlyList<SplitOrderLineMove> Lines, Guid? ToTableId, int? GuestCount,
    string? Reason = null);

/// <param name="PaymentMode">Enum member name: "Cash", "Card", "ESewa", "Khalti", "BankTransfer", "Cheque", "Pdc", "StaffCredit", "Credit", or "RoomCharge".</param>
/// <param name="EmployeeId">The staff member charged — required whenever
/// PaymentMode is "StaffCredit" (their dining tab), ignored otherwise.</param>
/// <param name="CustomerId">The party charged — required whenever PaymentMode
/// is "Credit" (a charged-to-account bill), ignored otherwise. Tags the order
/// with the customer so the closing sale posts to Sundry Debtors.</param>
/// <param name="RoomStayId">The in-house stay charged — required whenever
/// PaymentMode is "RoomCharge" (room service / restaurant billed to the room),
/// ignored otherwise. The amount is posted to that stay's folio with
/// FolioCharge.SourceOrderId = this order, so it is collected at check-out.</param>
public record AddPaymentRequest(decimal Amount, string PaymentMode, string? PaidByLabel,
    string? ChequeBankName, string? ChequeNumber, DateOnly? ChequeDate, Guid? EmployeeId = null,
    Guid? CustomerId = null, Guid? RoomStayId = null);

/// <param name="BillType">"Pan" (SI) or "Vat" (TI) — decides which IRD serial
/// sequence the closing bill draws from.</param>
/// <param name="CustomerId">Optional party to tag onto the bill at close time,
/// shown as the bill's customer in reports.</param>
/// <param name="TerminalName">The POS terminal/register that raised this bill.</param>
/// <param name="TerminalName">The POS terminal/register that raised this bill.</param>
/// <param name="OrderDateBs">The IRD business date in Bikram Sambat, "yyyy/MM/dd"
/// — stamped onto the bill at close time so the printed receipt and the Sales
/// journal carry the same uniform B.S. day the Purchase invoices do.</param>
public record CloseBillRequest(string BillType, Guid? CustomerId = null, string? TerminalName = null,
    string? OrderDateBs = null);

public record ApplyDiscountOfferRequest(Guid DiscountOfferId);

/// <param name="DiscountType">Enum member name: "Percent" or "Amount".</param>
public record ApplyManualDiscountRequest(string DiscountType, decimal Value);

public record KotPrintResultDto(string Station, int LineCount, bool IsReprint, string TicketNumber);

/// <summary>One immutable kitchen/bar ticket snapshot (see KotTicket). TicketNumber
/// is what was printed, e.g. KOT-ORD-10108-1; Kind is Kot for the kitchen and
/// Bot for the bar. The lines are copies taken at send time.</summary>
public record KotTicketLineDto(
    Guid Id, Guid? OrderLineId, Guid? ProductId, string ItemName, decimal Quantity, string? Note);

public record KotTicketDto(
    Guid Id, string TicketNumber, string Kind, string Station, bool IsReprint,
    DateTime PrintedAtUtc, IReadOnlyList<KotTicketLineDto> Lines);

/// <summary>One line on the kitchen display screen. KotStatus is the enum
/// member name: "Sent" (punched to the kitchen, still to make), "Preparing"
/// (started) or "Ready" (released by the kitchen — from now on the POS can't
/// cancel or reduce it).</summary>
public record KitchenLineDto(
    Guid Id, Guid ProductId, string ProductName, decimal Quantity, string? Note,
    string KotStatus, string? KotStation, DateTime? ReleasedAtUtc, int? PrepTimeMinutes);

/// <summary>One order/ticket on the kitchen display screen, carrying only that
/// station's in-flight lines (Sent / Preparing / Ready).</summary>
public record KitchenTicketDto(
    Guid OrderId, string OrderNumber, string OrderType, string? TableNumber, int? GuestCount,
    DateTime OpenedAtUtc, string? Note, IReadOnlyList<KitchenLineDto> Lines);

public record CancelOrderRequest(string Reason);

public record RemoveLineRequest(string Reason);

/// <summary>What one stale-draft sweep pass did: how many drafts it cancelled,
/// how many it deliberately left alone (with payments / kitchen-released items
/// -- those need a human), and which order numbers changed, for the log line.
/// See IOrderService.CancelStaleDraftsAsync.</summary>
public record StaleDraftSweepResult(
    int Cancelled, int SkippedWithPayments, int SkippedWithReleasedItems,
    IReadOnlyList<string> CancelledOrderNumbers);
