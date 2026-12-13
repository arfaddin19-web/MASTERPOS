using MasterPOS.Application.Common;
using MasterPOS.Application.Hotel;
using MasterPOS.Api.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Hotel (HMS) — city ledger: corporate accounts. Every Company-mode
/// guest-bill payment charges a party; receipts pay it down; the screen shows
/// who owes what.</summary>
[Authorize]
[RequireHotelPermission]
[ApiController]
[Route("api/hotel")]
public class HotelCityLedgerController : ControllerBase
{
    private readonly IHotelCityLedgerService _ledger;

    public HotelCityLedgerController(IHotelCityLedgerService ledger) => _ledger = ledger;

    [HttpGet("city-ledger")]
    public async Task<ActionResult<IReadOnlyList<CityLedgerRowDto>>> List(CancellationToken ct = default)
        => Ok(await _ledger.ListAsync(ct));

    [HttpGet("city-ledger/{partyId:guid}/entries")]
    public async Task<ActionResult<IReadOnlyList<CityLedgerEntryDto>>> Entries(Guid partyId, CancellationToken ct = default)
        => Ok(await _ledger.EntriesAsync(partyId, ct));

    [HttpPost("city-ledger/{partyId:guid}/receipts")]
    public async Task<ActionResult<CityLedgerRowDto>> AddReceipt(Guid partyId, [FromBody] AddCityLedgerReceiptRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _ledger.AddReceiptAsync(partyId, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
