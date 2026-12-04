namespace MasterPOS.Application.Appointments;

// Appointment (barber/salon booking) DTOs. Plain records, no envelope — the
// API returns these directly from Ok(...) and errors as { message }.

public record AppointmentDto(
    Guid Id,
    Guid? BranchId,
    DateOnly AppointmentDate,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string ClientName,
    string? Phone,
    string ServiceName,
    string? StaffName,
    decimal? ChargeAmount,
    string Status,
    string? Notes);

public record CreateAppointmentRequest(
    DateOnly AppointmentDate,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string ClientName,
    string? Phone,
    string ServiceName,
    string? StaffName,
    decimal? ChargeAmount,
    string? Notes);

public record UpdateAppointmentRequest(
    DateOnly AppointmentDate,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string ClientName,
    string? Phone,
    string ServiceName,
    string? StaffName,
    decimal? ChargeAmount,
    string? Notes);

public record UpdateAppointmentStatusRequest(string Status);

/// <summary>Previously used Service/Staff values for the pick-or-type
/// dropdowns — most-used first so the usual choices are one click away.</summary>
public record AppointmentOptionsDto(
    IReadOnlyList<string> Services,
    IReadOnlyList<string> Staff);

// --- Reports -------------------------------------------------------------

/// <summary>One line of the appointment register (date-range detail list).</summary>
public record AppointmentRegisterRowDto(
    Guid Id,
    DateOnly AppointmentDate,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string ClientName,
    string? Phone,
    string ServiceName,
    string? StaffName,
    decimal? ChargeAmount,
    string Status,
    string? Notes);

public record AppointmentRegisterDto(
    DateOnly FromDate,
    DateOnly ToDate,
    int Total,
    int BookedCount,
    int CompletedCount,
    int CancelledCount,
    int NoShowCount,
    decimal Revenue,
    IReadOnlyList<AppointmentRegisterRowDto> Rows);

/// <summary>Status summary row — one per lifecycle state (zeros included).</summary>
public record AppointmentStatusRowDto(string Status, int Count, decimal Revenue);

/// <summary>Per-day row (dates with no bookings still appear).</summary>
public record AppointmentDayRowDto(
    DateOnly Date, int Total, int Booked, int Completed, int Cancelled, int NoShow,
    int RevenueAppointments, decimal Revenue);

/// <summary>Per-staff row — StaffName "Unassigned" buckets blank staff.</summary>
public record AppointmentStaffRowDto(
    string StaffName, int Total, int Booked, int Completed, int Cancelled, int NoShow,
    int RevenueAppointments, decimal Revenue);

public record AppointmentSummaryDto(
    DateOnly FromDate,
    DateOnly ToDate,
    int Total,
    decimal Revenue,
    IReadOnlyList<AppointmentStatusRowDto> ByStatus,
    IReadOnlyList<AppointmentDayRowDto> ByDay,
    IReadOnlyList<AppointmentStaffRowDto> ByStaff);
