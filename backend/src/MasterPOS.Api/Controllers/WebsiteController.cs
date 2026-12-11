using MasterPOS.Api.Web;
using MasterPOS.Application.Common;
using MasterPOS.Application.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>
/// The website's ADMIN panel — authenticated, the counterpart to the anonymous
/// <c>/api/web</c> routes. Two subjects:
///
/// <c>GET/POST/PUT/DELETE api/website/delivery-zones</c>
///     the delivery AREAS the checkout offers, each with its own charge and
///     optional minimum order — this is where the client sets pricing by
///     distance, without touching code.
///
/// <c>GET  api/website/orders</c>                    web orders, newest first
/// <c>PATCH api/website/orders/{id}/fulfilment</c>    move one along (and cancel
///                                                   the POS bill with it)
///
/// <c>[Authorize]</c> only — the same as every other settings-shaped controller
/// in the product (server-side per-feature enforcement exists solely for the
/// hotel module today); the SPA route guard is what limits who reaches it.
/// </summary>
[ApiController]
[Authorize]
[Route("api/website")]
public class WebsiteController : ControllerBase
{
    private readonly IWebsiteAdminService _admin;
    private readonly WebOrderIngestService _ingest;

    public WebsiteController(IWebsiteAdminService admin, WebOrderIngestService ingest)
    {
        _admin = admin;
        _ingest = ingest;
    }

    // ------------------------------------------------------ delivery areas

    [HttpGet("delivery-zones")]
    [ProducesResponseType(typeof(IReadOnlyList<DeliveryZoneDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<DeliveryZoneDto>>> ListZones(CancellationToken ct)
        => Ok(await _admin.ListZonesAsync(ct));

    [HttpPost("delivery-zones")]
    [ProducesResponseType(typeof(DeliveryZoneDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DeliveryZoneDto>> CreateZone(DeliveryZoneUpsertRequest request, CancellationToken ct)
    {
        try { return Ok(await _admin.CreateZoneAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("delivery-zones/{id:guid}")]
    [ProducesResponseType(typeof(DeliveryZoneDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DeliveryZoneDto>> UpdateZone(Guid id, DeliveryZoneUpsertRequest request, CancellationToken ct)
    {
        try { return Ok(await _admin.UpdateZoneAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("delivery-zones/{id:guid}")]
    public async Task<ActionResult> DeleteZone(Guid id, CancellationToken ct)
    {
        try
        {
            await _admin.DeleteZoneAsync(id, ct);
            return NoContent();
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ------------------------------------------------------------ web orders

    [HttpGet("orders")]
    [ProducesResponseType(typeof(IReadOnlyList<WebOrderAdminDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<WebOrderAdminDto>>> ListOrders(CancellationToken ct)
    {
        // Settle payments that arrived while nobody was watching (the customer
        // paid, closed the tab, and the poll died with it) BEFORE the panel
        // reads — the staff view is often the first place anyone looks.
        // Best-effort and throttled to a couple of provider calls per refresh:
        // a provider outage must never stop the list from rendering.
        try
        {
            await _ingest.RefreshPendingPaymentsAsync(3, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // swallow: reconciliation is a bonus, the list is the contract
        }

        return Ok(await _admin.ListOrdersAsync(ct));
    }

    [HttpPatch("orders/{id:guid}/fulfilment")]
    public async Task<ActionResult> UpdateFulfilment(Guid id, UpdateFulfilmentRequest request, CancellationToken ct)
    {
        try
        {
            await _admin.UpdateFulfilmentAsync(id, request, ct);
            return NoContent();
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Takes the money back off a paid web order: the payments come
    /// off the POS bill through the ordinary removal path (so the books, Day
    /// End and the audit all see it), and the web row becomes Refunded.</summary>
    [HttpPost("orders/{id:guid}/refund")]
    public async Task<ActionResult> Refund(Guid id, CancellationToken ct)
    {
        try
        {
            await _admin.RefundPaymentAsync(id, ct);
            return NoContent();
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
