using MasterPOS.Application.Common;
using MasterPOS.Application.Hotel;
using MasterPOS.Api.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Hotel (HMS) — guest folios: the running bill of a stay. Post
/// charges, take payments, read the bill and settle &amp; check out.</summary>
[Authorize]
[RequireHotelPermission]
[ApiController]
[Route("api/hotel")]
public class HotelFolioController : ControllerBase
{
    private readonly IHotelFolioService _folios;

    public HotelFolioController(IHotelFolioService folios) => _folios = folios;

    [HttpGet("folios")]
    public async Task<ActionResult<IReadOnlyList<FolioSummaryDto>>> List([FromQuery] string? status = null, CancellationToken ct = default)
        => Ok(await _folios.ListAsync(status, ct));

    [HttpGet("folios/{id:guid}")]
    public async Task<ActionResult<FolioDto>> Get(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _folios.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpGet("folios/stay/{stayId:guid}")]
    public async Task<ActionResult<FolioDto>> GetForStay(Guid stayId, CancellationToken ct = default)
    {
        try { return Ok(await _folios.GetOrCreateForStayAsync(stayId, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("folios/{id:guid}/charges")]
    public async Task<ActionResult<FolioDto>> PostCharge(Guid id, PostFolioChargeRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _folios.PostChargeAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("folios/{id:guid}/payments")]
    public async Task<ActionResult<FolioDto>> AddPayment(Guid id, AddFolioPaymentRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _folios.AddPaymentAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("folios/{id:guid}/settle")]
    public async Task<ActionResult<FolioDto>> Settle(Guid id, SettleFolioRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _folios.SettleAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- Corrections — every one posts the opposite row instead of deleting
    // history, so the audit trail and the printed bill keep both sides.
    [HttpPost("folios/{id:guid}/charges/{chargeId:guid}/void")]
    public async Task<ActionResult<FolioDto>> VoidCharge(Guid id, Guid chargeId, [FromBody] FolioCorrectionRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _folios.VoidChargeAsync(id, chargeId, request?.Reason ?? "", ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("folios/{id:guid}/payments/{paymentId:guid}/refund")]
    public async Task<ActionResult<FolioDto>> RefundPayment(Guid id, Guid paymentId, [FromBody] FolioCorrectionRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _folios.RefundPaymentAsync(id, paymentId, request?.Reason ?? "", ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("folios/{id:guid}/void")]
    public async Task<ActionResult<FolioDto>> VoidFolio(Guid id, [FromBody] FolioCorrectionRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _folios.VoidAsync(id, request?.Reason ?? "", ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Pays back a bill's excess credit (review D4) — reason
    /// mandatory; POST so it rides the front-desk Create permission like the
    /// other money-taking routes.</summary>
    [HttpPost("folios/{id:guid}/refund-excess")]
    public async Task<ActionResult<FolioDto>> RefundExcess(Guid id, [FromBody] RefundExcessRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _folios.RefundExcessAsync(id, request?.Reason ?? "", request?.PaymentMode, request?.CompanyPartyId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
