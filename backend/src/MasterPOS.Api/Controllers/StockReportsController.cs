using MasterPOS.Application.Common;
using MasterPOS.Application.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>The Stock Register / Item Ledger, Reorder Suggestions and the
/// perpetual-inventory opening-value cutover screen. Reads never touch
/// StockLedgerEntries; the one write here is a journal entry, and it is a
/// journal only — the stock ledger itself is never rewritten by it.</summary>
[Authorize]
[ApiController]
[Route("api/inventory/reports")]
public class StockReportsController : ControllerBase
{
    private readonly IStockReportService _reports;
    private readonly IOpeningStockValueService _openingStockValue;

    public StockReportsController(IStockReportService reports, IOpeningStockValueService openingStockValue)
    {
        _reports = reports;
        _openingStockValue = openingStockValue;
    }

    [HttpGet("ledger")]
    public async Task<ActionResult<IReadOnlyList<StockLedgerEntryDto>>> Ledger(
        [FromQuery] Guid? productId, [FromQuery] Guid? warehouseId,
        [FromQuery] DateOnly? fromDate, [FromQuery] DateOnly? toDate, CancellationToken ct)
        => Ok(await _reports.GetLedgerAsync(productId, warehouseId, fromDate, toDate, ct));

    [HttpGet("balances")]
    public async Task<ActionResult<IReadOnlyList<StockBalanceDto>>> Balances([FromQuery] Guid? warehouseId, CancellationToken ct)
        => Ok(await _reports.GetBalancesAsync(warehouseId, ct));

    [HttpGet("stock-summary")]
    public async Task<ActionResult<IReadOnlyList<StockSummaryRowDto>>> StockSummary(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] Guid? warehouseId, [FromQuery] Guid? productId, CancellationToken ct)
        => Ok(await _reports.GetStockSummaryAsync(fromDate, toDate, warehouseId, productId, ct));

    [HttpGet("reorder-suggestions")]
    public async Task<ActionResult<IReadOnlyList<ReorderSuggestionDto>>> ReorderSuggestions(CancellationToken ct)
        => Ok(await _reports.GetReorderSuggestionsAsync(ct));

    /// <summary>Preview of the one-time opening stock value: totals, product
    /// count, warehouse breakdown, and — once it exists — what was posted and
    /// when. Safe to call repeatedly; it writes nothing.</summary>
    [HttpGet("opening-stock-value")]
    public async Task<ActionResult<OpeningStockValueDto>> OpeningStockValue(
        [FromQuery] DateOnly date, CancellationToken ct)
    {
        try { return Ok(await _openingStockValue.PreviewAsync(date, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Posts Dr Stock in Hand / Cr Capital Account for stock on hand
    /// at perpetual-inventory cutover. One-shot: a second attempt returns 400
    /// with the reason, and so does any attempt made once Stock in Hand has
    /// already moved.</summary>
    [HttpPost("opening-stock-value")]
    public async Task<ActionResult<OpeningStockValueDto>> PostOpeningStockValue(
        [FromQuery] DateOnly date, CancellationToken ct)
    {
        try { return Ok(await _openingStockValue.PostAsync(date, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
