using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/accounting/opening-balances")]
public class OpeningBalancesController : ControllerBase
{
    private readonly IOpeningBalanceService _balances;

    public OpeningBalancesController(IOpeningBalanceService balances) => _balances = balances;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<OpeningBalanceDto>>> List(CancellationToken ct)
        => Ok(await _balances.ListAsync(ct));

    /// <summary>Preview of the next OP- number for the New form (nothing reserved).</summary>
    [HttpGet("next-number")]
    public async Task<ActionResult<NextOpeningBalanceNumberDto>> GetNextNumber([FromQuery] DateOnly date, CancellationToken ct)
    {
        try { return Ok(await _balances.GetNextNumberAsync(date, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Every OP- voucher (one row per voucher, newest first).</summary>
    [HttpGet("vouchers")]
    public async Task<ActionResult<IReadOnlyList<OpeningBalanceVoucherSummaryDto>>> ListVouchers(CancellationToken ct)
        => Ok(await _balances.ListVouchersAsync(ct));

    /// <summary>One voucher's lines. Takes the number as a QUERY parameter —
    /// "OP-3-83/84" contains a slash, which must not travel as a route segment.</summary>
    [HttpGet("voucher")]
    public async Task<ActionResult<OpeningBalanceVoucherDto>> GetVoucher([FromQuery] string number, CancellationToken ct)
    {
        try { return Ok(await _balances.GetVoucherAsync(number, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("voucher")]
    public async Task<ActionResult<OpeningBalanceVoucherDto>> CreateVoucher(CreateOpeningBalanceVoucherRequest request, CancellationToken ct)
    {
        try { return Ok(await _balances.CreateVoucherAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("voucher")]
    public async Task<IActionResult> DeleteVoucher([FromQuery] string number, CancellationToken ct)
    {
        try { await _balances.DeleteVoucherAsync(number, ct); return NoContent(); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<OpeningBalanceDto>> Create(UpsertOpeningBalanceRequest request, CancellationToken ct)
    {
        try { return Ok(await _balances.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<OpeningBalanceDto>> Update(Guid id, UpsertOpeningBalanceRequest request, CancellationToken ct)
    {
        try { return Ok(await _balances.UpdateAsync(id, request, ct)); }
        catch (AppException ex) when (ex.Message == "Opening balance not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        try { await _balances.DeleteAsync(id, ct); return NoContent(); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }
}
