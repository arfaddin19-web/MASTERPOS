using MasterPOS.Application.Common;
using MasterPOS.Application.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/sales/returns")]
public class SalesReturnsController : ControllerBase
{
    private readonly ISalesReturnService _returns;

    public SalesReturnsController(ISalesReturnService returns) => _returns = returns;

    /// <summary>The day's paid bills that are still returnable — pick a date,
    /// the list shows what was sold on it.</summary>
    [HttpGet("billable")]
    public async Task<ActionResult<IReadOnlyList<BillableSaleDto>>> ListBillable([FromQuery] DateOnly date, CancellationToken ct)
        => Ok(await _returns.ListBillableAsync(date, ct));

    /// <summary>Full detail of one returnable bill (header + lines + totals) so
    /// the return can be entered billing-style — tick items/quantities for a
    /// partial return, or take everything for a full-bill return.</summary>
    [HttpGet("billable/{orderId:guid}")]
    public async Task<ActionResult<ReturnableBillDto>> GetBillable(Guid orderId, CancellationToken ct)
    {
        try { return Ok(await _returns.GetReturnableBillAsync(orderId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>The next credit-note number ("CN-1-83/84") — preview only.</summary>
    [HttpGet("next-number")]
    public async Task<ActionResult<NextCreditNoteNumberDto>> NextNumber(CancellationToken ct)
        => Ok(await _returns.GetNextCreditNoteNumberAsync(ct));

    /// <summary>Posts a credit note. <c>lines</c> is optional — omit it for a
    /// full-bill return, or send the exact per-line quantities to return a
    /// subset of the items.</summary>
    [HttpPost]
    public async Task<ActionResult<SalesReturnDto>> Post(CreateSalesReturnRequest request, CancellationToken ct)
    {
        try { return Ok(await _returns.PostAsync(request.OrderId, request.Reason, request.Lines, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SalesReturnDto>> Get(Guid id, CancellationToken ct)
    {
        try { return Ok(await _returns.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SalesReturnDto>>> List(
        CancellationToken ct, [FromQuery] DateOnly? fromDate = null, [FromQuery] DateOnly? toDate = null)
        => Ok(await _returns.ListAsync(fromDate, toDate, ct));

    /// <summary>Atomically bumps a credit note's print count (original +
    ///  reprints) and returns the new count the reprint's "Copy of Invoice (n)"
    ///  label derives from — same contract as the bills' register-invoice-print.</summary>
    [HttpPost("{id:guid}/register-print")]
    public async Task<ActionResult<int>> RegisterPrint(Guid id, CancellationToken ct)
    {
        try { return Ok(await _returns.RegisterPrintAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}