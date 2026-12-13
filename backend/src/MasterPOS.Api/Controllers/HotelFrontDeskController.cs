using MasterPOS.Application.Common;
using MasterPOS.Application.Hotel;
using MasterPOS.Api.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Hotel (HMS) Phase 2 — Front Desk: guests, reservations, check-in
/// and check-out, the room board, housekeeping and the night audit. Shares the
/// api/hotel route tree with the Phase 1 masters controller.</summary>
[Authorize]
[RequireHotelPermission]
[ApiController]
[Route("api/hotel")]
public class HotelFrontDeskController : ControllerBase
{
    private readonly IHotelGuestService _guests;
    private readonly IHotelReservationService _reservations;
    private readonly IHotelFrontDeskService _frontDesk;
    private readonly IHotelHousekeepingService _housekeeping;
    private readonly IHotelNightAuditService _nightAudit;
    private readonly IHotelNotificationService _notifications;

    public HotelFrontDeskController(
        IHotelGuestService guests,
        IHotelReservationService reservations,
        IHotelFrontDeskService frontDesk,
        IHotelHousekeepingService housekeeping,
        IHotelNightAuditService nightAudit,
        IHotelNotificationService notifications)
    {
        _guests = guests;
        _reservations = reservations;
        _frontDesk = frontDesk;
        _housekeeping = housekeeping;
        _nightAudit = nightAudit;
        _notifications = notifications;
    }

    // ---- Guests --------------------------------------------------------
    [HttpGet("guests")]
    public async Task<ActionResult<IReadOnlyList<GuestDto>>> ListGuests([FromQuery] string? search = null, [FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _guests.ListAsync(search, activeOnly, ct));

    [HttpGet("guests/{id:guid}")]
    public async Task<ActionResult<GuestDto>> GetGuest(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _guests.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("guests")]
    public async Task<ActionResult<GuestDto>> CreateGuest(UpsertGuestRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _guests.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("guests/{id:guid}")]
    public async Task<ActionResult<GuestDto>> UpdateGuest(Guid id, UpsertGuestRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _guests.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("guests/{id:guid}/active")]
    public async Task<ActionResult<GuestDto>> SetGuestActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _guests.SetActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpGet("guests/{id:guid}/history")]
    public async Task<ActionResult<GuestHistoryDto>> GetGuestHistory(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _guests.GetHistoryAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---- Reservations --------------------------------------------------
    [HttpGet("reservations")]
    public async Task<ActionResult<IReadOnlyList<ReservationDto>>> ListReservations([FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null, [FromQuery] string? status = null, CancellationToken ct = default)
        => Ok(await _reservations.ListAsync(from, to, status, ct));

    [HttpGet("reservations/{id:guid}")]
    public async Task<ActionResult<ReservationDto>> GetReservation(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _reservations.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("reservations")]
    public async Task<ActionResult<ReservationDto>> CreateReservation(UpsertReservationRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _reservations.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("reservations/{id:guid}")]
    public async Task<ActionResult<ReservationDto>> UpdateReservation(Guid id, UpsertReservationRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _reservations.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("reservations/{id:guid}/status")]
    public async Task<ActionResult<ReservationDto>> SetReservationStatus(Guid id, [FromBody] SetReservationStatusRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _reservations.SetStatusAsync(id, request.Status, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Zeroes a priced cancellation/no-show fee with a mandatory
    /// reason (review F8) — PATCH so it rides the reservation's Edit
    /// permission in the route→feature table.</summary>
    [HttpPatch("reservations/{id:guid}/waive-fee")]
    public async Task<ActionResult<ReservationDto>> WaiveCancellationFee(Guid id, [FromBody] WaiveCancellationFeeRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _reservations.WaiveCancellationFeeAsync(id, request.Reason ?? "", ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Room-type availability for the booking screen (review F11) —
    /// GET so it rides HotelFrontDesk's View permission.</summary>
    [HttpGet("front-desk/availability")]
    public async Task<ActionResult<IReadOnlyList<RoomTypeAvailabilityDto>>> Availability([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct = default)
    {
        try { return Ok(await _frontDesk.GetAvailabilityAsync(from, to, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- Stay changes (extend / move room / end early = settle & check out)
    [HttpPost("front-desk/stays/{stayId:guid}/extend")]    public async Task<ActionResult<RoomStayDto>> ExtendStay(Guid stayId, [FromBody] ExtendStayRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _frontDesk.ExtendStayAsync(stayId, request.ExpectedCheckOut, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("front-desk/stays/{stayId:guid}/move")]
    public async Task<ActionResult<RoomStayDto>> MoveRoom(Guid stayId, [FromBody] MoveStayRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _frontDesk.MoveRoomAsync(stayId, request.RoomId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- Advances (money taken against a booking before arrival) ----------
    [HttpGet("reservations/{id:guid}/advances")]
    public async Task<ActionResult<IReadOnlyList<ReservationPaymentDto>>> ListReservationAdvances(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _reservations.ListAdvancesAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("reservations/{id:guid}/advances")]
    public async Task<ActionResult<ReservationDto>> AddReservationAdvance(Guid id, AddReservationAdvanceRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _reservations.AddAdvanceAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("reservations/{id:guid}/advances/{paymentId:guid}")]
    public async Task<ActionResult<ReservationDto>> RemoveReservationAdvance(Guid id, Guid paymentId, CancellationToken ct = default)
    {
        try { return Ok(await _reservations.RemoveAdvanceAsync(id, paymentId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- Front desk ----------------------------------------------------
    [HttpGet("front-desk/room-board")]
    public async Task<ActionResult<IReadOnlyList<RoomBoardRowDto>>> RoomBoard(CancellationToken ct = default)
        => Ok(await _frontDesk.RoomBoardAsync(ct));

    [HttpGet("front-desk/stays")]
    public async Task<ActionResult<IReadOnlyList<RoomStayDto>>> ListStays([FromQuery] bool inHouseOnly = true, CancellationToken ct = default)
        => Ok(await _frontDesk.ListStaysAsync(inHouseOnly, ct));

    [HttpGet("front-desk/arrivals")]
    public async Task<ActionResult<IReadOnlyList<ReservationDto>>> Arrivals([FromQuery] DateOnly? date = null, CancellationToken ct = default)
        => Ok(await _frontDesk.ArrivalsAsync(date ?? DateOnly.FromDateTime(DateTime.UtcNow), ct));

    [HttpPost("front-desk/check-in")]
    public async Task<ActionResult<RoomStayDto>> CheckIn(CheckInRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _frontDesk.CheckInAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("front-desk/stays/{id:guid}/check-out")]
    public async Task<ActionResult<RoomStayDto>> CheckOut(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _frontDesk.CheckOutAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- Housekeeping --------------------------------------------------
    [HttpPatch("housekeeping/rooms/{roomId:guid}")]
    public async Task<ActionResult<RoomBoardRowDto>> SetRoomStatus(Guid roomId, HousekeepingUpdateRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _housekeeping.SetStatusAsync(roomId, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- Night audit ---------------------------------------------------
    [HttpGet("night-audit")]
    public async Task<ActionResult<NightAuditDto>> NightAudit(CancellationToken ct = default)
        => Ok(await _nightAudit.GetAsync(ct));

    [HttpPost("night-audit/run")]
    public async Task<ActionResult<NightAuditDto>> RunNightAudit(RunNightAuditRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _nightAudit.RunAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Undoes the most recent audit — reverses the room-night charges
    /// it posted (settled folios keep theirs — closed history) and rolls the
    /// business date back, so it can be run again.</summary>
    [HttpPost("night-audit/reopen")]
    public async Task<ActionResult<NightAuditDto>> ReopenNightAudit([FromBody] FolioCorrectionRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _nightAudit.ReopenAsync(request?.Reason ?? "", ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- Notifications (the hotel bell) ------------------------------------
    /// <summary>The bell's feed: computed daily alerts (arrivals due, overdue
    /// departures, night audit behind) + the latest stored events (an online
    /// booking arriving, …). On this controller so the coverage test enforces
    /// the `notifications` route mapping like every other hotel segment.</summary>
    [HttpGet("notifications")]
    public async Task<ActionResult<HotelNotificationFeedDto>> Notifications(CancellationToken ct = default)
        => Ok(await _notifications.GetFeedAsync(ct));

    [HttpPost("notifications/read-all")]
    public async Task<ActionResult<int>> MarkNotificationsRead(CancellationToken ct = default)
    {
        try { return Ok(await _notifications.MarkAllReadAsync(ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
