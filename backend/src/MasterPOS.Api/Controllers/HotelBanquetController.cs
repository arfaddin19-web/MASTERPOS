using MasterPOS.Application.Common;
using MasterPOS.Application.Hotel;
using MasterPOS.Api.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Hotel (HMS) Banquet — halls, packages and event bookings, the
/// dropped dbo.Banquet* tables rebuilt as a real module. Everything lives
/// under the single `banquet` route segment so one entry in
/// <see cref="RequireHotelPermissionAttribute.HotelRouteFeatures"/> gates the
/// whole tree (feature: HotelBanquet), and the coverage test reflects over
/// this controller like the other four.</summary>
[Authorize]
[RequireHotelPermission]
[ApiController]
[Route("api/hotel")]
public class HotelBanquetController : ControllerBase
{
    private readonly IHotelBanquetService _banquet;

    public HotelBanquetController(IHotelBanquetService banquet) => _banquet = banquet;

    // ---- halls ------------------------------------------------------------

    [HttpGet("banquet/halls")]
    public async Task<ActionResult<IReadOnlyList<BanquetHallDto>>> ListHalls(
        [FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _banquet.ListHallsAsync(activeOnly, ct));

    [HttpPost("banquet/halls")]
    public async Task<ActionResult<BanquetHallDto>> CreateHall(UpsertBanquetHallRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _banquet.CreateHallAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("banquet/halls/{id:guid}")]
    public async Task<ActionResult<BanquetHallDto>> UpdateHall(Guid id, UpsertBanquetHallRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _banquet.UpdateHallAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("banquet/halls/{id:guid}/active")]
    public async Task<ActionResult<BanquetHallDto>> SetHallActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _banquet.SetHallActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- packages ---------------------------------------------------------

    [HttpGet("banquet/packages")]
    public async Task<ActionResult<IReadOnlyList<BanquetPackageDto>>> ListPackages(
        [FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _banquet.ListPackagesAsync(activeOnly, ct));

    [HttpPost("banquet/packages")]
    public async Task<ActionResult<BanquetPackageDto>> CreatePackage(UpsertBanquetPackageRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _banquet.CreatePackageAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("banquet/packages/{id:guid}")]
    public async Task<ActionResult<BanquetPackageDto>> UpdatePackage(Guid id, UpsertBanquetPackageRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _banquet.UpdatePackageAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("banquet/packages/{id:guid}/active")]
    public async Task<ActionResult<BanquetPackageDto>> SetPackageActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _banquet.SetPackageActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- bookings ---------------------------------------------------------

    [HttpGet("banquet/bookings")]
    public async Task<ActionResult<IReadOnlyList<BanquetBookingDto>>> ListBookings(
        [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
        => Ok(await _banquet.ListBookingsAsync(from, to, status, ct));

    [HttpPost("banquet/bookings")]
    public async Task<ActionResult<BanquetBookingDto>> CreateBooking(UpsertBanquetBookingRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _banquet.CreateBookingAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("banquet/bookings/{id:guid}")]
    public async Task<ActionResult<BanquetBookingDto>> UpdateBooking(Guid id, UpsertBanquetBookingRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _banquet.UpdateBookingAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("banquet/bookings/{id:guid}/status")]
    public async Task<ActionResult<BanquetBookingDto>> SetBookingStatus(Guid id, [FromBody] SetBanquetBookingStatusRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _banquet.SetBookingStatusAsync(id, request.Status, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
