using MasterPOS.Application.Common;
using MasterPOS.Application.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>The branch-wide close of a business day (Day End on the billing
/// floor). Ending a day freezes it — new sales/returns/payouts for that date
/// are rejected until the day is reopened.</summary>
[Authorize]
[ApiController]
[Route("api/business-days")]
public class BusinessDaysController : ControllerBase
{
    private readonly IBusinessDayService _days;

    public BusinessDaysController(IBusinessDayService days) => _days = days;

    /// <summary>The Z-style recap for a business date: whether it is closed,
    /// the ledger totals and every terminal's closed session.</summary>
    [HttpGet("summary")]
    public async Task<ActionResult<BusinessDaySummaryDto>> Summary([FromQuery] DateOnly businessDate, CancellationToken ct)
        => Ok(await _days.GetSummaryAsync(businessDate, ct));

    /// <summary>End the business day against the operator's declared cash total.</summary>
    [HttpPost("end")]
    public async Task<ActionResult<BusinessDaySummaryDto>> End(EndDayRequest request, CancellationToken ct)
    {
        try { return Ok(await _days.EndAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Reopen a closed business day so billing can continue.</summary>
    [HttpPost("reopen")]
    public async Task<ActionResult<BusinessDaySummaryDto>> Reopen([FromQuery] DateOnly businessDate, CancellationToken ct)
    {
        try { return Ok(await _days.ReopenAsync(businessDate, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}