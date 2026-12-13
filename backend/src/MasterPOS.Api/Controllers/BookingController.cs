using MasterPOS.Api.Web;
using MasterPOS.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MasterPOS.Api.Controllers;

/// <summary>
/// The booking engine's public routes — the second anonymous, write-capable
/// surface in the app (after website ordering):
///
/// <c>GET  /api/booking/availability</c>  priced, bookable room types for a range
/// <c>POST /api/booking/reservations</c>    place one online booking
///
/// Guarding, in layers (the same doctrine as WebOrdersController):
///
///  1. <c>BookingEngine:Enabled</c> is false by default → 404 on both routes,
///     so an install that never asked for online booking exposes nothing;
///  2. <c>[EnableRateLimiting("weborders")]</c> caps bookings per client IP
///     (the LAN-safe policy — it also applies to header-less callers);
///  3. the ingest service re-validates every field, gates the room type
///     against the REAL availability numbers and prices it from the default
///     plan (a site can lie about anything it sends).
///
/// <c>[AllowAnonymous]</c> is documentation, not a bypass — there is no global
/// fallback policy, and the page has no user to log in as.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/booking")]
public class BookingController : ControllerBase
{
    private readonly BookingEngineOptions _options;
    private readonly BookingIngestService _booking;

    public BookingController(BookingEngineOptions options, BookingIngestService booking)
    {
        _options = options;
        _booking = booking;
    }

    /// <summary>Priced room types for the range (worst-night availability).
    /// Not rate limited: the page fires it once per date change, and the
    /// "weborders" policy is sized for ORDERS.</summary>
    [HttpGet("availability")]
    [ProducesResponseType(typeof(PublicAvailabilityDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicAvailabilityDto>> Availability(
        [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct = default)
    {
        if (!_options.Enabled)
            return NotFound(new { message = "Online booking is not enabled on this server." });

        try
        {
            return Ok(await _booking.GetAvailabilityAsync(from, to, ct));
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Places one booking (status Confirmed — it lands in the front
    /// desk's arrivals like any other).</summary>
    [HttpPost("reservations")]
    [EnableRateLimiting("weborders")]
    [ProducesResponseType(typeof(PublicBookingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicBookingDto>> Book(
        [FromBody] PublicBookingRequest request, CancellationToken ct = default)
    {
        if (!_options.Enabled)
            return NotFound(new { message = "Online booking is not enabled on this server." });

        try
        {
            return Ok(await _booking.CreateBookingAsync(request, ct));
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
