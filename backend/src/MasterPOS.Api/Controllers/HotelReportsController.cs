using MasterPOS.Application.Hotel;
using MasterPOS.Api.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Hotel (HMS) reports — occupancy/revenue, arrivals &amp; departures,
/// in-house, foreign-guest register, revenue by department, cancellations and
/// VAT. Under the api/hotel/reports route tree.</summary>
[Authorize]
[RequireHotelPermission]
[ApiController]
[Route("api/hotel/reports")]
public class HotelReportsController : ControllerBase
{
    private readonly IHotelReportService _reports;

    public HotelReportsController(IHotelReportService reports) => _reports = reports;

    [HttpGet("occupancy")]
    public async Task<ActionResult<OccupancyReportDto>> Occupancy(
        [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct = default)
        => Ok(await _reports.GetOccupancyAsync(from, to, ct));

    [HttpGet("arrivals-departures")]
    public async Task<ActionResult<ArrivalsDeparturesReportDto>> ArrivalsDepartures(
        [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct = default)
        => Ok(await _reports.GetArrivalsDeparturesAsync(from, to, ct));

    [HttpGet("in-house")]
    public async Task<ActionResult<IReadOnlyList<InHouseRowDto>>> InHouse(CancellationToken ct = default)
        => Ok(await _reports.GetInHouseAsync(ct));

    [HttpGet("foreign-guests")]
    public async Task<ActionResult<IReadOnlyList<ForeignGuestRowDto>>> ForeignGuests(
        [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null, CancellationToken ct = default)
        => Ok(await _reports.GetForeignGuestsAsync(from, to, ct));

    [HttpGet("revenue-department")]
    public async Task<ActionResult<RevenueDepartmentReportDto>> RevenueByDepartment(
        [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] decimal vatRate = 13m, CancellationToken ct = default)
        => Ok(await _reports.GetRevenueByDepartmentAsync(from, to, vatRate, ct));

    [HttpGet("cancellations")]
    public async Task<ActionResult<CancellationReportDto>> Cancellations(
        [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct = default)
        => Ok(await _reports.GetCancellationsAsync(from, to, ct));

    [HttpGet("vat-summary")]
    public async Task<ActionResult<HotelVatSummaryDto>> VatSummary(
        [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] decimal vatRate = 13m, CancellationToken ct = default)
        => Ok(await _reports.GetVatSummaryAsync(from, to, vatRate, ct));
}
