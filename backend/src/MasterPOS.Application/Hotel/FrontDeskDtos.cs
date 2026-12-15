namespace MasterPOS.Application.Hotel;

// ---------------------------------------------------------------------------
// Hotel / HMS Phase 2 — Front Desk DTOs (Guests, Reservations, stays,
// room board/housekeeping and the night audit). Enum-valued fields travel as
// strings on the wire, matching the Phase 1 convention.
// ---------------------------------------------------------------------------

public class GuestDto
{
    public Guid Id { get; set; }
    public string GuestName { get; set; } = null!;
    public string Phone { get; set; } = null!;
    public string? Email { get; set; }
    public string? Nationality { get; set; }
    public string? City { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? IdType { get; set; }
    public string? IdNumber { get; set; }
    public string? VisaType { get; set; }
    public string? VisaNumber { get; set; }
    public DateOnly? VisaExpiry { get; set; }
    public string? Company { get; set; }
    public bool IsVip { get; set; }
    public bool IsDoNotRent { get; set; }
    public string? DoNotRentReason { get; set; }
    public string? Preferences { get; set; }
    public decimal LoyaltyPoints { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertGuestRequest
{
    public string GuestName { get; set; } = null!;
    public string Phone { get; set; } = null!;
    public string? Email { get; set; }
    public string? Nationality { get; set; }
    public string? City { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? IdType { get; set; }
    public string? IdNumber { get; set; }
    public string? VisaType { get; set; }
    public string? VisaNumber { get; set; }
    public DateOnly? VisaExpiry { get; set; }
    public string? Company { get; set; }
    public bool IsVip { get; set; }
    public bool IsDoNotRent { get; set; }
    public string? DoNotRentReason { get; set; }
    public string? Preferences { get; set; }
    public decimal LoyaltyPoints { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Visit history for a guest, calculated from stays and bills
/// (never typed in) — recap 3.5.</summary>
public class GuestHistoryDto
{
    public int Stays { get; set; }
    public DateOnly? LastStayDate { get; set; }
    public string? LastStayRoomType { get; set; }
    public decimal TotalSpent { get; set; }
    public string CurrencyCode { get; set; } = "";
}

// ---- Reservations ---------------------------------------------------------

public class ReservationRoomDto
{
    public Guid Id { get; set; }
    public Guid RoomTypeId { get; set; }
    public string RoomTypeName { get; set; } = null!;
    public Guid? RoomId { get; set; }
    public string? RoomNumber { get; set; }
    public decimal NightlyRate { get; set; }
}

public class ReservationDto
{
    public Guid Id { get; set; }
    public string ReservationNumber { get; set; } = null!;
    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = null!;
    public Guid? GuestCategoryId { get; set; }
    public string? GuestCategoryName { get; set; }
    public Guid? RatePlanId { get; set; }
    public string? RatePlanName { get; set; }
    public DateOnly ArrivalDate { get; set; }
    public DateOnly DepartureDate { get; set; }
    public int Nights { get; set; }
    public int Adults { get; set; }
    public int Children { get; set; }
    public string Source { get; set; } = null!;
    public string Status { get; set; } = null!;
    public string? CompanyOrAgent { get; set; }
    public decimal AdvanceAmount { get; set; }
    /// <summary>Fee priced when the booking was cancelled/no-showed (0 = free).
    /// What is OWED — collected separately against the booking.</summary>
    public decimal CancellationFeeAmount { get; set; }
    public Guid? CurrencyId { get; set; }
    public string? SpecialRequests { get; set; }
    public string? Notes { get; set; }
    public DateTime? HoldUntilUtc { get; set; }
    public Guid? StayId { get; set; }
    public List<ReservationRoomDto> Rooms { get; set; } = new();
}

public class ReservationRoomInput
{
    public Guid RoomTypeId { get; set; }
    public decimal NightlyRate { get; set; }
}

public class UpsertReservationRequest
{
    public Guid GuestId { get; set; }
    public Guid? GuestCategoryId { get; set; }
    public Guid? RatePlanId { get; set; }
    public DateOnly ArrivalDate { get; set; }
    public DateOnly DepartureDate { get; set; }
    public int Adults { get; set; } = 1;
    public int Children { get; set; }
    public string Source { get; set; } = "WalkIn";
    public string Status { get; set; } = "Confirmed";
    public string? CompanyOrAgent { get; set; }
    public decimal AdvanceAmount { get; set; }
    public Guid? CurrencyId { get; set; }
    public string? SpecialRequests { get; set; }
    public string? Notes { get; set; }
    public List<ReservationRoomInput> Rooms { get; set; } = new();
}

public class SetReservationStatusRequest
{
    public string Status { get; set; } = null!;
}

/// <summary>Zeroes a priced cancellation/no-show fee — reason is mandatory.</summary>
public class WaiveCancellationFeeRequest
{
    public string Reason { get; set; } = null!;
}

// ---- Master folio (shared group bill) -------------------------------------

/// <summary>The container: a named account covering several room folios.</summary>
public class MasterFolioDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? CustomerName { get; set; }
    public string? Phone { get; set; }
    public string? Notes { get; set; }
    public int MemberCount { get; set; }
    public int OpenCount { get; set; }
    public decimal TotalCharges { get; set; }
    public decimal TotalPaid { get; set; }
    /// <summary>Σ member balances (each projected like a normal bill, so the
    /// pending service charge is included).</summary>
    public decimal TotalBalance { get; set; }
    public bool AllSettled { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>One room's bill inside a master.</summary>
public class MasterFolioMemberDto
{
    public Guid FolioId { get; set; }
    public Guid RoomStayId { get; set; }
    public string RoomNumber { get; set; } = "";
    public string GuestName { get; set; } = "";
    public string Status { get; set; } = "";
    public decimal TotalCharges { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal Balance { get; set; }
    /// <summary>Whether settling needs the minibar confirmation (the
    /// company-wide setting, surfaced per member for the group's prompt).</summary>
    public bool MinibarCheckRequired { get; set; }
}

public class MasterFolioDetailDto
{
    public MasterFolioDto Master { get; set; } = new();
    public List<MasterFolioMemberDto> Members { get; set; } = new();
}

public class CreateMasterFolioRequest
{
    public string Name { get; set; } = null!;
    public string? CustomerName { get; set; }
    public string? Phone { get; set; }
    public string? Notes { get; set; }
    public List<Guid> FolioIds { get; set; } = new();
}

public class UpdateMasterFolioRequest
{
    public string Name { get; set; } = null!;
    public string? CustomerName { get; set; }
    public string? Phone { get; set; }
    public string? Notes { get; set; }
}

public class LinkMasterFolioRequest
{
    public Guid FolioId { get; set; }
}

/// <summary>One tender against the whole group: applied to the open members
/// in room order — a member whose share is covered settles immediately, the
/// rest take partial payments until the money runs out.</summary>
public class SettleMasterFolioRequest
{
    public string? PaymentMode { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public bool MinibarChecked { get; set; }
    public Guid? CompanyPartyId { get; set; }
}

/// <summary>Stay change: push the expected check-out out (extend).</summary>
public class ExtendStayRequest
{
    public DateOnly ExpectedCheckOut { get; set; }
}

/// <summary>Stay change: move the in-house guest to another room.</summary>
public class MoveStayRequest
{
    public Guid RoomId { get; set; }
}

/// <summary>Room-type availability over a date range — the WORST night's
/// demand (in-house stays + Tentative/Confirmed reservations) against the
/// type's active rooms, minus out-of-order ones. Bookings used to discover
/// shortages only at check-in (review F11).</summary>
public class RoomTypeAvailabilityDto
{
    public Guid RoomTypeId { get; set; }
    public string RoomTypeName { get; set; } = "";
    public int TotalRooms { get; set; }
    public int Booked { get; set; }
    public int OutOfOrder { get; set; }
    public int Available { get; set; }
}

/// <summary>One advance/deposit tendered against a booking — the money behind
/// <see cref="ReservationDto.AdvanceAmount"/>.</summary>
public class ReservationPaymentDto
{
    public Guid Id { get; set; }
    public string PaymentMode { get; set; } = "";
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
}

/// <param name="PaymentMode">"Cash" | "Card" | "Qr" | "Company" | "Bank" | "Other"
/// — the same tender vocabulary the guest folio uses.</param>
public class AddReservationAdvanceRequest
{
    public string PaymentMode { get; set; } = "Cash";
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}

// ---- Stays (check-in / check-out) -----------------------------------------

public class RoomStayDto
{
    public Guid Id { get; set; }
    public Guid RoomId { get; set; }
    public string RoomNumber { get; set; } = null!;
    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = null!;
    public DateTime CheckInAtUtc { get; set; }
    public DateOnly ExpectedCheckOut { get; set; }
    public DateTime? CheckOutAtUtc { get; set; }
    public string Status { get; set; } = null!;
}

public class CheckInRequest
{
    public Guid RoomId { get; set; }
    public Guid? ReservationId { get; set; }
    public Guid? ReservationRoomId { get; set; }
    public Guid GuestId { get; set; }
    public string? GuestName { get; set; }
    public DateOnly ExpectedCheckOut { get; set; }

    /// <summary>Optional agreed nightly rate for a walk-in; when omitted (or for
    /// a reservation check-in) the rate is resolved from the reservation room
    /// line. The night audit posts folio room charges from this.</summary>
    public decimal? NightlyRate { get; set; }
}

// ---- Room board / housekeeping --------------------------------------------

public class RoomBoardRowDto
{
    public Guid RoomId { get; set; }
    public string RoomNumber { get; set; } = null!;
    public Guid RoomTypeId { get; set; }
    public string RoomTypeName { get; set; } = null!;
    public string? FloorBlockName { get; set; }
    public string Occupancy { get; set; } = null!;
    public string Housekeeping { get; set; } = null!;
    public Guid? CurrentStayId { get; set; }
    public string? GuestName { get; set; }
    public DateOnly? ExpectedCheckOut { get; set; }
    public bool DueOut { get; set; }
    public string? Notes { get; set; }
}

public class HousekeepingUpdateRequest
{
    public string? Occupancy { get; set; }
    public string? Housekeeping { get; set; }
    public string? Notes { get; set; }
}

// ---- Night audit ----------------------------------------------------------

public class NightAuditDto
{
    public DateOnly BusinessDate { get; set; }
    public DateOnly NextBusinessDate { get; set; }
    public DateTime? LastRunAtUtc { get; set; }
    public int InHouse { get; set; }
    public int ArrivalsDue { get; set; }
    public int DeparturesDue { get; set; }
    public int DirtyRooms { get; set; }
    public int PendingItems { get; set; }
    public int RoomChargeCount { get; set; }
    public decimal RoomChargeAmount { get; set; }
    public string? LastNotes { get; set; }
}

public class RunNightAuditRequest
{
    public string? Notes { get; set; }
}
