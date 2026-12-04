using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Contra vouchers — Tally's F6: a transfer between two of the
/// company's own asset ledgers (Cash ↔ Bank), posted as one journal and
/// labelled <c>Contra</c> everywhere a voucher type is shown. Part of the
/// Accounts module, so it sits under the same JournalVoucher permission as
/// the manual JV screen.</summary>
[Authorize]
[ApiController]
[Route("api/accounting/contras")]
public class ContraVoucherController : ControllerBase
{
    private readonly IContraVoucherService _contras;

    public ContraVoucherController(IContraVoucherService contras) => _contras = contras;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ContraDto>>> List([FromQuery] int? count, CancellationToken ct)
    {
        try { return Ok(await _contras.ListAsync(count ?? 50, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<ContraDto>> Create(CreateContraRequest request, CancellationToken ct)
    {
        try { return Ok(await _contras.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
