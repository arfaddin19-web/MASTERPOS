using MasterPOS.Application.Common;
using MasterPOS.Application.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>The kitchen display (KDS) feed: which orders are waiting to be
/// made, and the kitchen's release ("sent from kitchen") action that locks a
/// line against cancellation at the POS. Same Order feature as the POS — a
/// kitchen login needs no extra permission setup.</summary>
[Authorize]
[ApiController]
[Route("api/sales/kitchen")]
public class KitchenController : ControllerBase
{
    private readonly IOrderService _orders;

    public KitchenController(IOrderService orders) => _orders = orders;

    /// <param name="station">Optional "Kitchen" or "Bar" filter; omit for both.</param>
    [HttpGet("tickets")]
    public async Task<ActionResult<IReadOnlyList<KitchenTicketDto>>> ListTickets([FromQuery] string? station, CancellationToken ct)
    {
        try { return Ok(await _orders.ListKitchenTicketsAsync(station, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Mark a line as done and released by the kitchen (Sent → Ready).
    /// From this moment the POS can no longer cancel or reduce it.</summary>
    [HttpPost("orders/{orderId:guid}/lines/{lineId:guid}/release")]
    public async Task<ActionResult<KitchenTicketDto>> Release(Guid orderId, Guid lineId, CancellationToken ct)
    {
        try { return Ok(await _orders.ReleaseKitchenLineAsync(orderId, lineId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Undo an accidental release (Ready → Sent) — the item goes back
    /// into the prep queue.</summary>
    [HttpPost("orders/{orderId:guid}/lines/{lineId:guid}/unrelease")]
    public async Task<ActionResult<KitchenTicketDto>> Unrelease(Guid orderId, Guid lineId, CancellationToken ct)
    {
        try { return Ok(await _orders.UnreleaseKitchenLineAsync(orderId, lineId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}