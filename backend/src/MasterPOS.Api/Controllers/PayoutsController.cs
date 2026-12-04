using MasterPOS.Application.Common;
using MasterPOS.Application.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Till payouts — money drawn out of the cash drawer during the day
/// (Payout Entry on the billing floor). Each payout auto-posts a journal
/// (Debit the chosen cash-out account, Credit Cash); voiding one posts the
/// mirror journal so the drawer audit always nets back to zero.</summary>
[Authorize]
[ApiController]
[Route("api/payouts")]
public class PayoutsController : ControllerBase
{
    private readonly IPayoutService _payouts;

    public PayoutsController(IPayoutService payouts) => _payouts = payouts;

    [HttpPost]
    public async Task<ActionResult<PayoutDto>> Create(CreatePayoutRequest request, CancellationToken ct)
    {
        try { return Ok(await _payouts.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PayoutDto>>> List(
        CancellationToken ct, [FromQuery] DateOnly? fromDate = null, [FromQuery] DateOnly? toDate = null)
        => Ok(await _payouts.ListAsync(fromDate, toDate, ct));

    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<PayoutDto>> Void(Guid id, CancellationToken ct)
    {
        try { return Ok(await _payouts.VoidAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}