using MasterPOS.Application.Common;
using MasterPOS.Application.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Stock-settlement (damaged/expired/lost write-off) vouchers — the
/// per-warehouse settle sheet (balances for the products you picked) and
/// posting the write-off. Creating a settlement *is* posting it.</summary>
[Authorize]
[ApiController]
[Route("api/inventory/settlements")]
public class StockSettlementsController : ControllerBase
{
    private readonly IStockSettlementService _settlements;

    public StockSettlementsController(IStockSettlementService settlements) => _settlements = settlements;

    [HttpGet("next-number")]
    public async Task<ActionResult<NextStockSettlementNumberDto>> NextNumber([FromQuery] DateOnly date, CancellationToken ct)
    {
        try { return Ok(await _settlements.GetNextNumberAsync(date, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("settle-sheet")]
    public async Task<ActionResult<IReadOnlyList<StockAdjustmentCountDto>>> SettleSheet(
        [FromQuery] Guid warehouseId, [FromQuery] string? productIds, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<Guid>? requested = null;
            if (!string.IsNullOrWhiteSpace(productIds))
            {
                var parsed = productIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(Guid.Parse).ToList();
                requested = parsed;
            }
            return Ok(await _settlements.GetSettleSheetAsync(warehouseId, requested, ct));
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<StockSettlementDto>> Create(CreateStockSettlementRequest request, CancellationToken ct)
    {
        try
        {
            var created = await _settlements.CreateAsync(request, ct);
            return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<StockSettlementDto>> Get(Guid id, CancellationToken ct)
    {
        try { return Ok(await _settlements.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<StockSettlementDto>>> List(
        [FromQuery] string? status, [FromQuery] Guid? productId, [FromQuery] Guid? warehouseId, CancellationToken ct)
    {
        try { return Ok(await _settlements.ListAsync(status, productId, warehouseId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
