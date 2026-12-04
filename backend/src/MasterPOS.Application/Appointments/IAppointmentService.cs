namespace MasterPOS.Application.Appointments;

/// <summary>CRUD + status changes + day/week listing for the barber booking
/// schedule, and the two report reads (register detail, period summary).</summary>
public interface IAppointmentService
{
    Task<AppointmentDto> CreateAsync(CreateAppointmentRequest request, CancellationToken ct = default);
    Task<AppointmentDto> UpdateAsync(Guid id, UpdateAppointmentRequest request, CancellationToken ct = default);
    Task<AppointmentDto> UpdateStatusAsync(Guid id, UpdateAppointmentStatusRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<AppointmentDto> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Distinct service and barber names ever booked, most-used
    /// first — powers the pick-or-type dropdowns.</summary>
    Task<AppointmentOptionsDto> GetOptionsAsync(CancellationToken ct = default);

    /// <summary>Bookings between fromDate..toDate (defaults: today..today),
    /// optionally filtered by status, staff or a client/phone/service search.</summary>
    Task<IReadOnlyList<AppointmentDto>> ListAsync(
        DateOnly? fromDate, DateOnly? toDate, string? status, string? staffName,
        string? search, Guid? branchId, CancellationToken ct = default);

    Task<AppointmentRegisterDto> GetRegisterAsync(
        DateOnly fromDate, DateOnly toDate, string? status, string? staffName,
        Guid? branchId, CancellationToken ct = default);

    Task<AppointmentSummaryDto> GetSummaryAsync(
        DateOnly fromDate, DateOnly toDate, Guid? branchId, CancellationToken ct = default);
}
