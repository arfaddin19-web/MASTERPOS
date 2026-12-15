using MasterPOS.Application.Common;
using MasterPOS.Application.Hotel;
using MasterPOS.Api.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Hotel (HMS) Phase 1 masters. Grouped under one route tree
/// (api/hotel/...) to keep the growing master set together — see the Router
/// in the SPA for the matching pages.</summary>
[Authorize]
[RequireHotelPermission]
[ApiController]
[Route("api/hotel")]
public class HotelMastersController : ControllerBase
{
    private readonly IHotelCurrencyService _currencies;
    private readonly IHotelExchangeRateService _rates;
    private readonly IHotelAmenityService _amenities;
    private readonly IHotelRoomTypeService _roomTypes;
    private readonly IHotelFloorBlockService _floorBlocks;
    private readonly IHotelRoomService _rooms;
    private readonly IHotelGuestCategoryService _guestCategories;
    private readonly IHotelCancellationPolicyService _policies;
    private readonly IHotelRatePlanService _ratePlans;

    public HotelMastersController(
        IHotelCurrencyService currencies,
        IHotelExchangeRateService rates,
        IHotelAmenityService amenities,
        IHotelRoomTypeService roomTypes,
        IHotelFloorBlockService floorBlocks,
        IHotelRoomService rooms,
        IHotelGuestCategoryService guestCategories,
        IHotelCancellationPolicyService policies,
        IHotelRatePlanService ratePlans)
    {
        _currencies = currencies;
        _rates = rates;
        _amenities = amenities;
        _roomTypes = roomTypes;
        _floorBlocks = floorBlocks;
        _rooms = rooms;
        _guestCategories = guestCategories;
        _policies = policies;
        _ratePlans = ratePlans;
    }

    // ---- Currencies ----------------------------------------------------
    [HttpGet("currencies")]
    public async Task<ActionResult<IReadOnlyList<CurrencyDto>>> ListCurrencies([FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _currencies.ListAsync(activeOnly, ct));

    [HttpGet("currencies/{id:guid}")]
    public async Task<ActionResult<CurrencyDto>> GetCurrency(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _currencies.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("currencies")]
    public async Task<ActionResult<CurrencyDto>> CreateCurrency(UpsertCurrencyRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _currencies.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("currencies/{id:guid}")]
    public async Task<ActionResult<CurrencyDto>> UpdateCurrency(Guid id, UpsertCurrencyRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _currencies.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("currencies/{id:guid}/active")]
    public async Task<ActionResult<CurrencyDto>> SetCurrencyActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _currencies.SetActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---- Exchange rates ------------------------------------------------
    [HttpGet("exchange-rates")]
    public async Task<ActionResult<IReadOnlyList<ExchangeRateDto>>> ListRates([FromQuery] Guid? currencyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct = default)
        => Ok(await _rates.ListAsync(currencyId, from, to, ct));

    [HttpPost("exchange-rates")]
    public async Task<ActionResult<ExchangeRateDto>> UpsertRate(UpsertExchangeRateRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _rates.UpsertAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("exchange-rates/{id:guid}")]
    public async Task<IActionResult> DeleteRate(Guid id, CancellationToken ct = default)
    {
        try { await _rates.DeleteAsync(id, ct); return NoContent(); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---- Amenities -----------------------------------------------------
    [HttpGet("amenities")]
    public async Task<ActionResult<IReadOnlyList<AmenityDto>>> ListAmenities([FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _amenities.ListAsync(activeOnly, ct));

    [HttpPost("amenities")]
    public async Task<ActionResult<AmenityDto>> CreateAmenity(UpsertAmenityRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _amenities.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("amenities/{id:guid}")]
    public async Task<ActionResult<AmenityDto>> UpdateAmenity(Guid id, UpsertAmenityRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _amenities.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("amenities/{id:guid}/active")]
    public async Task<ActionResult<AmenityDto>> SetAmenityActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _amenities.SetActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---- Room types ----------------------------------------------------
    [HttpGet("room-types")]
    public async Task<ActionResult<IReadOnlyList<RoomTypeDto>>> ListRoomTypes([FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _roomTypes.ListAsync(activeOnly, ct));

    [HttpGet("room-types/{id:guid}")]
    public async Task<ActionResult<RoomTypeDto>> GetRoomType(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _roomTypes.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("room-types")]
    public async Task<ActionResult<RoomTypeDto>> CreateRoomType(UpsertRoomTypeRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _roomTypes.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("room-types/{id:guid}")]
    public async Task<ActionResult<RoomTypeDto>> UpdateRoomType(Guid id, UpsertRoomTypeRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _roomTypes.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("room-types/{id:guid}/active")]
    public async Task<ActionResult<RoomTypeDto>> SetRoomTypeActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _roomTypes.SetActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---- Floor / blocks ------------------------------------------------
    [HttpGet("floor-blocks")]
    public async Task<ActionResult<IReadOnlyList<FloorBlockDto>>> ListFloorBlocks([FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _floorBlocks.ListAsync(activeOnly, ct));

    [HttpPost("floor-blocks")]
    public async Task<ActionResult<FloorBlockDto>> CreateFloorBlock(UpsertFloorBlockRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _floorBlocks.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("floor-blocks/{id:guid}")]
    public async Task<ActionResult<FloorBlockDto>> UpdateFloorBlock(Guid id, UpsertFloorBlockRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _floorBlocks.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("floor-blocks/{id:guid}/active")]
    public async Task<ActionResult<FloorBlockDto>> SetFloorBlockActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _floorBlocks.SetActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---- Rooms ---------------------------------------------------------
    [HttpGet("rooms")]
    public async Task<ActionResult<IReadOnlyList<RoomDto>>> ListRooms([FromQuery] Guid? roomTypeId, [FromQuery] Guid? floorBlockId, [FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _rooms.ListAsync(roomTypeId, floorBlockId, activeOnly, ct));

    [HttpGet("rooms/{id:guid}")]
    public async Task<ActionResult<RoomDto>> GetRoom(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _rooms.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("rooms")]
    public async Task<ActionResult<RoomDto>> CreateRoom(UpsertRoomRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _rooms.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("rooms/{id:guid}")]
    public async Task<ActionResult<RoomDto>> UpdateRoom(Guid id, UpsertRoomRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _rooms.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("rooms/{id:guid}/active")]
    public async Task<ActionResult<RoomDto>> SetRoomActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _rooms.SetActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("rooms/generate")]
    public async Task<ActionResult<object>> GenerateRooms(GenerateRoomsRequest request, CancellationToken ct = default)
    {
        try { return Ok(new { roomsCreated = await _rooms.GenerateAsync(request, ct) }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---- Guest categories ----------------------------------------------
    [HttpGet("guest-categories")]
    public async Task<ActionResult<IReadOnlyList<GuestCategoryDto>>> ListGuestCategories([FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _guestCategories.ListAsync(activeOnly, ct));

    [HttpPost("guest-categories")]
    public async Task<ActionResult<GuestCategoryDto>> CreateGuestCategory(UpsertGuestCategoryRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _guestCategories.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Seeds the three nationality presets (DOMESTIC/SAARC/
    /// INTERNATIONAL) idempotently by code — running it twice never
    /// duplicates. Returns the full category list afterwards.</summary>
    [HttpPost("guest-categories/presets")]
    public async Task<ActionResult<IReadOnlyList<GuestCategoryDto>>> CreateGuestCategoryPresets(CancellationToken ct = default)
    {
        try { return Ok(await _guestCategories.CreatePresetsAsync(ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("guest-categories/{id:guid}")]
    public async Task<ActionResult<GuestCategoryDto>> UpdateGuestCategory(Guid id, UpsertGuestCategoryRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _guestCategories.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("guest-categories/{id:guid}/active")]
    public async Task<ActionResult<GuestCategoryDto>> SetGuestCategoryActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _guestCategories.SetActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---- Cancellation policies -----------------------------------------
    [HttpGet("cancellation-policies")]
    public async Task<ActionResult<IReadOnlyList<CancellationPolicyDto>>> ListPolicies([FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _policies.ListAsync(activeOnly, ct));

    [HttpPost("cancellation-policies")]
    public async Task<ActionResult<CancellationPolicyDto>> CreatePolicy(UpsertCancellationPolicyRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _policies.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("cancellation-policies/{id:guid}")]
    public async Task<ActionResult<CancellationPolicyDto>> UpdatePolicy(Guid id, UpsertCancellationPolicyRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _policies.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("cancellation-policies/{id:guid}/active")]
    public async Task<ActionResult<CancellationPolicyDto>> SetPolicyActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _policies.SetActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---- Rate plans ----------------------------------------------------
    [HttpGet("rate-plans")]
    public async Task<ActionResult<IReadOnlyList<RatePlanDto>>> ListRatePlans([FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => Ok(await _ratePlans.ListAsync(activeOnly, ct));

    [HttpGet("rate-plans/{id:guid}")]
    public async Task<ActionResult<RatePlanDto>> GetRatePlan(Guid id, CancellationToken ct = default)
    {
        try { return Ok(await _ratePlans.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("rate-plans")]
    public async Task<ActionResult<RatePlanDto>> CreateRatePlan(UpsertRatePlanRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _ratePlans.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("rate-plans/{id:guid}")]
    public async Task<ActionResult<RatePlanDto>> UpdateRatePlan(Guid id, UpsertRatePlanRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _ratePlans.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPatch("rate-plans/{id:guid}/active")]
    public async Task<ActionResult<RatePlanDto>> SetRatePlanActive(Guid id, [FromBody] SetActiveRequest request, CancellationToken ct = default)
    {
        try { return Ok(await _ratePlans.SetActiveAsync(id, request.IsActive, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }
}

/// <summary>Body for the PATCH .../active endpoints that toggle a master's
/// active flag without a full upsert.</summary>
public record SetActiveRequest(bool IsActive);
