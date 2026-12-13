namespace MasterPOS.Application.Hotel;

// ---------------------------------------------------------------------------
// Hotel / HMS — Reports. Mirrors the Hotel → Reports screens. Room figures are
// derived from reservations (rate lines); the restaurant side reuses the POS
// report service so hotel and POS VAT never drift apart.
// ---------------------------------------------------------------------------

public record OccupancyRowDto(
    DateOnly Date,
    int AvailableRooms,
    int OccupiedRooms,
    decimal OccupancyPercent,
    decimal RoomRevenue,
    decimal Adr,
    decimal RevPar);

public record OccupancyReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    int TotalAvailableRoomNights,
    int TotalOccupiedRoomNights,
    decimal AverageOccupancyPercent,
    decimal TotalRoomRevenue,
    decimal Adr,
    decimal RevPar,
    IReadOnlyList<OccupancyRowDto> Rows);

public record ReservationReportRowDto(
    string ReservationNumber,
    string GuestName,
    DateOnly ArrivalDate,
    DateOnly DepartureDate,
    int Nights,
    int Rooms,
    string Status,
    string Source,
    string? CompanyOrAgent);

public record ArrivalsDeparturesReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    int ArrivalCount,
    int DepartureCount,
    IReadOnlyList<ReservationReportRowDto> Arrivals,
    IReadOnlyList<ReservationReportRowDto> Departures);

public record InHouseRowDto(
    string RoomNumber,
    string RoomTypeName,
    string GuestName,
    DateTime CheckInAtUtc,
    DateOnly ExpectedCheckOut,
    int Nights);

public record ForeignGuestRowDto(
    string GuestName,
    string? Nationality,
    string? IdType,
    string? IdNumber,
    string? VisaType,
    string? VisaNumber,
    DateOnly? VisaExpiry,
    string Phone,
    string? Company);

public record DepartmentRevenueRowDto(
    string Department,
    decimal NetRevenue,
    decimal Vat,
    decimal GrossRevenue);

public record RevenueDepartmentReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    decimal VatRate,
    decimal TotalNetRevenue,
    decimal TotalVat,
    decimal TotalGrossRevenue,
    IReadOnlyList<DepartmentRevenueRowDto> Rows);

public record CancellationRowDto(
    string ReservationNumber,
    string GuestName,
    DateOnly ArrivalDate,
    DateOnly DepartureDate,
    string Status,
    string Source,
    string? CompanyOrAgent,
    int Rooms);

public record CancellationReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    int Count,
    IReadOnlyList<CancellationRowDto> Rows);

public record HotelVatSummaryDto(
    DateOnly FromDate,
    DateOnly ToDate,
    decimal VatRate,
    decimal RoomNet,
    decimal RoomVat,
    decimal RestaurantNet,
    decimal RestaurantVat,
    decimal FolioNet,
    decimal FolioVat,
    decimal TotalNet,
    decimal TotalVat);
