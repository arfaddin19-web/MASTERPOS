using System.Globalization;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Appointments;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Appointments;

public class AppointmentService : IAppointmentService
{
    /// <summary>Label the reports and filters use for appointments with no
    /// barber named (the shop's default chair).</summary>
    public const string UnassignedStaff = "Unassigned";

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public AppointmentService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<AppointmentDto> CreateAsync(CreateAppointmentRequest request, CancellationToken ct = default)
    {
        var appointment = new Appointment
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = _currentUser.BranchId,
        };
        Apply(appointment, request.AppointmentDate, request.StartTime, request.EndTime,
            request.ClientName, request.Phone, request.ServiceName, request.StaffName,
            request.ChargeAmount, request.Notes);

        await EnsureNoOverlapAsync(null, appointment, ct);
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync(ct);
        return ToDto(appointment);
    }

    public async Task<AppointmentDto> UpdateAsync(Guid id, UpdateAppointmentRequest request, CancellationToken ct = default)
    {
        var appointment = await GetOwnedAsync(id, ct);
        Apply(appointment, request.AppointmentDate, request.StartTime, request.EndTime,
            request.ClientName, request.Phone, request.ServiceName, request.StaffName,
            request.ChargeAmount, request.Notes);

        await EnsureNoOverlapAsync(id, appointment, ct);
        await _db.SaveChangesAsync(ct);
        return ToDto(appointment);
    }

    public async Task<AppointmentDto> UpdateStatusAsync(Guid id, UpdateAppointmentStatusRequest request, CancellationToken ct = default)
    {
        var appointment = await GetOwnedAsync(id, ct);
        appointment.Status = ParseStatus(request.Status);
        await _db.SaveChangesAsync(ct);
        return ToDto(appointment);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var appointment = await GetOwnedAsync(id, ct);
        appointment.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<AppointmentDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<AppointmentOptionsDto> GetOptionsAsync(CancellationToken ct = default)
    {
        // Grouped in SQL (CI collation makes case variants one group), ordered
        // by lifetime usage so the everyday choices sit at the top of the
        // dropdown. Capped — a shop's vocabulary is small; the cap only stops
        // a runaway list.
        var services = await BaseQuery()
            .GroupBy(a => a.ServiceName)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Select(g => g.Key)
            .Take(500)
            .ToListAsync(ct);

        var staff = await BaseQuery()
            .Where(a => a.StaffName != null)
            .GroupBy(a => a.StaffName!)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Select(g => g.Key)
            .Take(500)
            .ToListAsync(ct);

        return new AppointmentOptionsDto(services, staff);
    }

    public async Task<IReadOnlyList<AppointmentDto>> ListAsync(
        DateOnly? fromDate, DateOnly? toDate, string? status, string? staffName,
        string? search, Guid? branchId, CancellationToken ct = default)
    {
        var from = fromDate ?? DateOnly.FromDateTime(DateTime.Today);
        var to = toDate ?? from;
        if (to < from)
            throw new AppException("To date can't be before from date.");

        var query = BaseQuery()
            .Where(a => a.AppointmentDate >= from && a.AppointmentDate <= to);

        if (branchId is { } b)
            query = query.Where(a => a.BranchId == b);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var parsed = ParseStatus(status);
            query = query.Where(a => a.Status == parsed);
        }
        if (!string.IsNullOrWhiteSpace(staffName))
            query = ApplyStaffFilter(query, staffName);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(a =>
                a.ClientName.Contains(term)
                || (a.Phone != null && a.Phone.Contains(term))
                || a.ServiceName.Contains(term));
        }

        var appointments = await query
            .OrderBy(a => a.AppointmentDate)
            .ThenBy(a => a.StartTime)
            .ToListAsync(ct);
        return appointments.Select(ToDto).ToList();
    }

    public async Task<AppointmentRegisterDto> GetRegisterAsync(
        DateOnly fromDate, DateOnly toDate, string? status, string? staffName,
        Guid? branchId, CancellationToken ct = default)
    {
        ValidateRange(fromDate, toDate);

        var query = BaseQuery()
            .Where(a => a.AppointmentDate >= fromDate && a.AppointmentDate <= toDate);

        if (branchId is { } b)
            query = query.Where(a => a.BranchId == b);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var parsed = ParseStatus(status);
            query = query.Where(a => a.Status == parsed);
        }
        if (!string.IsNullOrWhiteSpace(staffName))
            query = ApplyStaffFilter(query, staffName);

        var rows = await query
            .OrderBy(a => a.AppointmentDate)
            .ThenBy(a => a.StartTime)
            .ToListAsync(ct);

        var booked = rows.Count(r => r.Status == AppointmentStatus.Booked);
        var completed = rows.Count(r => r.Status == AppointmentStatus.Completed);
        var cancelled = rows.Count(r => r.Status == AppointmentStatus.Cancelled);
        var noShow = rows.Count(r => r.Status == AppointmentStatus.NoShow);
        var revenue = rows.Where(r => r.Status == AppointmentStatus.Completed).Sum(r => r.ChargeAmount ?? 0m);

        return new AppointmentRegisterDto(
            fromDate, toDate, rows.Count, booked, completed, cancelled, noShow, revenue,
            rows.Select(r => new AppointmentRegisterRowDto(
                r.Id, r.AppointmentDate, r.StartTime, r.EndTime, r.ClientName, r.Phone,
                r.ServiceName, r.StaffName, r.ChargeAmount, r.Status.ToString(), r.Notes)).ToList());
    }

    public async Task<AppointmentSummaryDto> GetSummaryAsync(
        DateOnly fromDate, DateOnly toDate, Guid? branchId, CancellationToken ct = default)
    {
        ValidateRange(fromDate, toDate);

        var query = BaseQuery()
            .Where(a => a.AppointmentDate >= fromDate && a.AppointmentDate <= toDate);
        if (branchId is { } b)
            query = query.Where(a => a.BranchId == b);

        var rows = await query.ToListAsync(ct);

        // Status breakdown — one row per lifecycle state, zeros included so the
        // table always shows all four.
        var byStatus = new List<AppointmentStatusRowDto>();
        foreach (AppointmentStatus s in Enum.GetValues<AppointmentStatus>())
            byStatus.Add(new AppointmentStatusRowDto(
                s.ToString(),
                rows.Count(r => r.Status == s),
                rows.Where(r => r.Status == s).Sum(r => r.ChargeAmount ?? 0m)));

        // Per-day rows — every date in the range appears, even empty days
        // (same shape as the hotel occupancy report).
        var byDay = new List<AppointmentDayRowDto>();
        for (var date = fromDate; date <= toDate; date = date.AddDays(1))
        {
            var day = rows.Where(r => r.AppointmentDate == date).ToList();
            byDay.Add(new AppointmentDayRowDto(
                date, day.Count,
                day.Count(r => r.Status == AppointmentStatus.Booked),
                day.Count(r => r.Status == AppointmentStatus.Completed),
                day.Count(r => r.Status == AppointmentStatus.Cancelled),
                day.Count(r => r.Status == AppointmentStatus.NoShow),
                day.Count(r => r.Status == AppointmentStatus.Completed && r.ChargeAmount is not null),
                day.Where(r => r.Status == AppointmentStatus.Completed).Sum(r => r.ChargeAmount ?? 0m)));
        }

        // Per-staff rows — blank staff buckets into "Unassigned" (the shop's
        // default chair), compared case-insensitively after trimming.
        var byStaff = rows
            .GroupBy(r => StaffBucket(r.StaffName), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var list = g.ToList();
                return new AppointmentStaffRowDto(
                    g.Key.Length == 0 ? UnassignedStaff : g.Key,
                    list.Count,
                    list.Count(r => r.Status == AppointmentStatus.Booked),
                    list.Count(r => r.Status == AppointmentStatus.Completed),
                    list.Count(r => r.Status == AppointmentStatus.Cancelled),
                    list.Count(r => r.Status == AppointmentStatus.NoShow),
                    list.Count(r => r.Status == AppointmentStatus.Completed && r.ChargeAmount is not null),
                    list.Where(r => r.Status == AppointmentStatus.Completed).Sum(r => r.ChargeAmount ?? 0m));
            })
            .OrderByDescending(r => r.Revenue)
            .ThenBy(r => r.StaffName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var revenue = rows.Where(r => r.Status == AppointmentStatus.Completed).Sum(r => r.ChargeAmount ?? 0m);

        return new AppointmentSummaryDto(fromDate, toDate, rows.Count, revenue, byStatus, byDay, byStaff);
    }

    private IQueryable<Appointment> BaseQuery()
        => _db.Appointments.Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted);

    private static IQueryable<Appointment> ApplyStaffFilter(IQueryable<Appointment> query, string staffName)
    {
        if (staffName.Trim().Equals(UnassignedStaff, StringComparison.OrdinalIgnoreCase))
            return query.Where(a => a.StaffName == null || a.StaffName.Trim() == "");

        var normalized = staffName.Trim();
        return query.Where(a => a.StaffName != null && a.StaffName.Trim() == normalized);
    }

    /// <summary>Validate + assign an edit. Status is untouched — it only moves
    /// through UpdateStatusAsync.</summary>
    private static void Apply(Appointment appointment, DateOnly date, TimeOnly start, TimeOnly end,
        string clientName, string? phone, string serviceName, string? staffName,
        decimal? chargeAmount, string? notes)
    {
        if (string.IsNullOrWhiteSpace(clientName))
            throw new AppException("Client name is required.");
        if (string.IsNullOrWhiteSpace(serviceName))
            throw new AppException("Service is required.");
        if (clientName.Trim().Length > 120)
            throw new AppException("Client name can't exceed 120 characters.");
        if (serviceName.Trim().Length > 200)
            throw new AppException("Service can't exceed 200 characters.");
        if (phone is not null && phone.Trim().Length > 30)
            throw new AppException("Phone can't exceed 30 characters.");
        if (staffName is not null && staffName.Trim().Length > 120)
            throw new AppException("Barber name can't exceed 120 characters.");
        if (notes is not null && notes.Trim().Length > 500)
            throw new AppException("Notes can't exceed 500 characters.");
        if (end <= start)
            throw new AppException("End time must be after start time.");
        if (chargeAmount is < 0)
            throw new AppException("Charge amount can't be negative.");
        if (chargeAmount is > 9999999999999999.99m)
            throw new AppException("Charge amount is too large.");

        appointment.AppointmentDate = date;
        appointment.StartTime = start;
        appointment.EndTime = end;
        appointment.ClientName = clientName.Trim();
        appointment.Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        appointment.ServiceName = serviceName.Trim();
        appointment.StaffName = string.IsNullOrWhiteSpace(staffName) ? null : staffName.Trim();
        appointment.ChargeAmount = chargeAmount;
        appointment.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
    }

    /// <summary>Block double-booking: a new/edited slot may not overlap another
    /// non-cancelled booking of the same barber on the same date. Blank staff
    /// buckets together (single-barber shop, no names entered).</summary>
    private async Task EnsureNoOverlapAsync(Guid? excludeId, Appointment probe, CancellationToken ct)
    {
        var sameDay = await BaseQuery()
            .Where(a => a.AppointmentDate == probe.AppointmentDate
                && a.Status != AppointmentStatus.Cancelled
                && (excludeId == null || a.Id != excludeId))
            .Select(a => new { a.StartTime, a.EndTime, a.StaffName })
            .ToListAsync(ct);

        var bucket = StaffBucket(probe.StaffName);
        foreach (var other in sameDay)
        {
            if (!string.Equals(StaffBucket(other.StaffName), bucket, StringComparison.OrdinalIgnoreCase))
                continue;
            if (other.StartTime < probe.EndTime && probe.StartTime < other.EndTime)
            {
                var who = bucket.Length == 0 ? "The shop is" : $"'{probe.StaffName}' is";
                throw new AppException(
                    $"{who} already booked from {Hm(other.StartTime)} to {Hm(other.EndTime)} on {probe.AppointmentDate:yyyy-MM-dd}.");
            }
        }
    }

    private async Task<Appointment> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var appointment = await _db.Appointments
            .SingleOrDefaultAsync(a => a.Id == id && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct);
        return appointment ?? throw new AppException("Appointment not found.");
    }

    private static void ValidateRange(DateOnly fromDate, DateOnly toDate)
    {
        if (toDate < fromDate)
            throw new AppException("To date can't be before from date.");
    }

    private static AppointmentStatus ParseStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status) || !Enum.TryParse<AppointmentStatus>(status, true, out var parsed))
            throw new AppException(string.IsNullOrWhiteSpace(status)
                ? "Status is required."
                : $"Unknown appointment status '{status}'.");
        return parsed;
    }

    private static string StaffBucket(string? staffName)
        => string.IsNullOrWhiteSpace(staffName) ? "" : staffName.Trim();

    private static string Hm(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static AppointmentDto ToDto(Appointment a) => new(
        a.Id, a.BranchId, a.AppointmentDate, a.StartTime, a.EndTime,
        a.ClientName, a.Phone, a.ServiceName, a.StaffName,
        a.ChargeAmount, a.Status.ToString(), a.Notes);
}
