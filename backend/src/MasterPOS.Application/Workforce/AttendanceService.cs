using MasterPOS.Application.Common;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Workforce;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Workforce;

public class AttendanceService : IAttendanceService
{
    // How late past ShiftStart still counts as "Present" rather than "Late".
    private static readonly TimeSpan LateGrace = TimeSpan.FromMinutes(15);

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public AttendanceService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<AttendanceDto> CheckInAsync(CheckInRequest request, CancellationToken ct = default)
    {
        var employee = await GetOwnedEmployeeAsync(request.EmployeeId, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var now = DateTime.UtcNow;
        await EnsureNotFinalizedAsync(employee.Id, today, ct);

        var existing = await _db.Attendances.SingleOrDefaultAsync(
            a => a.EmployeeId == employee.Id && a.AttendanceDate == today && !a.IsDeleted, ct);
        if (existing is not null)
            throw new AppException($"'{employee.FullName}' is already checked in for today.");

        // The roster wins over the employee's own default shift for the day.
        var shiftStart = await GetEffectiveShiftStartAsync(employee.Id, today, ct);

        var status = AttendanceStatus.Present;
        if (shiftStart is { } start && TimeOnly.FromDateTime(now) > start.Add(LateGrace))
            status = AttendanceStatus.Late;

        var attendance = new Attendance
        {
            EmployeeId = employee.Id,
            AttendanceDate = today,
            CheckInAtUtc = now,
            Status = status,
        };
        _db.Attendances.Add(attendance);
        await _db.SaveChangesAsync(ct);

        return ToDto(await GetOwnedAsync(attendance.Id, ct));
    }

    public async Task<AttendanceDto> CheckOutAsync(Guid id, CancellationToken ct = default)
    {
        var attendance = await GetOwnedAsync(id, ct);
        if (attendance.CheckOutAtUtc is not null)
            throw new AppException("Already checked out.");
        if (attendance.CheckInAtUtc is not { } checkIn)
            throw new AppException("There's no check-in recorded to check out from.");
        await EnsureNotFinalizedAsync(attendance.EmployeeId, attendance.AttendanceDate, ct);

        var now = DateTime.UtcNow;
        attendance.CheckOutAtUtc = now;
        var standardHours = await GetEffectiveStandardHoursAsync(attendance.EmployeeId, attendance.AttendanceDate, ct);
        attendance.OvertimeHours = ComputeOvertimeHours(checkIn, now, standardHours);
        await _db.SaveChangesAsync(ct);

        return ToDto(attendance);
    }

    public async Task<AttendanceDto> MarkAsync(MarkAttendanceRequest request, CancellationToken ct = default)
    {
        if (!Enum.TryParse<AttendanceStatus>(request.Status, ignoreCase: true, out var status))
            throw new AppException($"Unknown attendance status '{request.Status}'.");
        if (request.OvertimeHours < 0)
            throw new AppException("Overtime hours can't be negative.");

        var employee = await GetOwnedEmployeeAsync(request.EmployeeId, ct);
        await EnsureNotFinalizedAsync(employee.Id, request.AttendanceDate, ct);

        var attendance = await _db.Attendances.SingleOrDefaultAsync(
            a => a.EmployeeId == employee.Id && a.AttendanceDate == request.AttendanceDate && !a.IsDeleted, ct);
        if (attendance is null)
        {
            attendance = new Attendance { EmployeeId = employee.Id, AttendanceDate = request.AttendanceDate };
            _db.Attendances.Add(attendance);
        }

        attendance.Status = status;
        attendance.CheckInAtUtc = request.CheckInAtUtc;
        attendance.CheckOutAtUtc = request.CheckOutAtUtc;
        attendance.OvertimeHours = request.OvertimeHours;
        await _db.SaveChangesAsync(ct);

        return ToDto(await GetOwnedAsync(attendance.Id, ct));
    }

    public async Task<IReadOnlyList<AttendanceDto>> ListAsync(
        Guid? employeeId = null, DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken ct = default)
    {
        var query = _db.Attendances
            .Include(a => a.Employee)
            .Where(a => a.Employee.CompanyId == _currentUser.CompanyId && !a.IsDeleted);

        if (employeeId is { } e) query = query.Where(a => a.EmployeeId == e);
        if (fromDate is { } from) query = query.Where(a => a.AttendanceDate >= from);
        if (toDate is { } to) query = query.Where(a => a.AttendanceDate <= to);

        var records = await query.OrderByDescending(a => a.AttendanceDate).ToListAsync(ct);
        return records.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<TodayAttendanceRowDto>> GetTodaySnapshotAsync(CancellationToken ct = default)
    {
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var employees = await _db.Employees
            .Where(e => e.CompanyId == _currentUser.CompanyId && e.BranchId == branchId && e.IsActive && !e.IsDeleted)
            .OrderBy(e => e.FullName)
            .ToListAsync(ct);
        if (employees.Count == 0) return Array.Empty<TodayAttendanceRowDto>();

        var employeeIds = employees.Select(e => e.Id).ToList();
        var todaysAttendance = await _db.Attendances
            .Where(a => employeeIds.Contains(a.EmployeeId) && a.AttendanceDate == today && !a.IsDeleted)
            .ToDictionaryAsync(a => a.EmployeeId, ct);
        var onApprovedLeaveToday = (await _db.LeaveRequests
            .Where(l => employeeIds.Contains(l.EmployeeId) && l.Status == LeaveStatus.Approved
                && l.FromDate <= today && l.ToDate >= today && !l.IsDeleted)
            .Select(l => l.EmployeeId)
            .ToListAsync(ct)).ToHashSet();
        var todaysRoster = (await _db.Rosters
            .Include(r => r.Shift).ThenInclude(s => s.Segments)
            .Where(r => employeeIds.Contains(r.EmployeeId) && r.RosterDate == today && !r.IsDeleted)
            .ToDictionaryAsync(r => r.EmployeeId, ct));

        return employees.Select(e =>
        {
            var roster = todaysRoster.GetValueOrDefault(e.Id);
            var shiftStart = roster?.Shift.StartTime ?? e.ShiftStart;
            var shiftEnd = roster?.Shift.EndTime ?? e.ShiftEnd;
            decimal? standardHours = roster is not null
                ? roster.Shift.StandardHours
                : e.ShiftStart is { } s && e.ShiftEnd is { } se ? BlockHours(s, se) : 0m;

            if (todaysAttendance.TryGetValue(e.Id, out var a))
                return new TodayAttendanceRowDto(e.Id, e.FullName, shiftStart, shiftEnd,
                    a.CheckInAtUtc, a.CheckOutAtUtc, a.OvertimeHours, a.Status.ToString(),
                    roster?.Shift.Name ?? null, standardHours);

            var status = onApprovedLeaveToday.Contains(e.Id) ? AttendanceStatus.OnLeave.ToString() : null;
            return new TodayAttendanceRowDto(e.Id, e.FullName, shiftStart, shiftEnd, null, null, null, status,
                roster?.Shift.Name ?? null, standardHours);
        }).ToList();
    }

    /// <summary>The monthly attendance review — the verification screen a manager
    /// goes through before locking a month for payroll.</summary>
    public async Task<IReadOnlyList<AttendanceReviewRowDto>> GetMonthlyReviewAsync(byte periodMonth, short periodYear, CancellationToken ct = default)
    {
        if (periodMonth is < 1 or > 12) throw new AppException("Month must be between 1 and 12.");
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");

        var employees = await _db.Employees
            .Where(e => e.CompanyId == _currentUser.CompanyId && e.BranchId == branchId && e.IsActive && !e.IsDeleted)
            .OrderBy(e => e.FullName)
            .ToListAsync(ct);
        var employeeIds = employees.Select(e => e.Id).ToList();
        if (employeeIds.Count == 0) return Array.Empty<AttendanceReviewRowDto>();

        var start = new DateOnly(periodYear, periodMonth, 1);
        var end = start.AddMonths(1).AddDays(-1);
        var attendance = (await _db.Attendances
            .Where(a => employeeIds.Contains(a.EmployeeId) && a.AttendanceDate >= start && a.AttendanceDate <= end && !a.IsDeleted)
            .ToListAsync(ct))
            .GroupBy(a => a.EmployeeId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var finalizations = await _db.AttendanceFinalizations
            .Where(f => employeeIds.Contains(f.EmployeeId) && f.PeriodMonth == periodMonth && f.PeriodYear == periodYear && !f.IsDeleted)
            .ToDictionaryAsync(f => f.EmployeeId, ct);

        return employees.Select(e =>
        {
            var rows = attendance.GetValueOrDefault(e.Id, new List<Attendance>());
            var fin = finalizations.GetValueOrDefault(e.Id);
            return new AttendanceReviewRowDto(
                e.Id, e.FullName,
                fin?.Status.ToString() ?? AttendanceFinalizationStatus.Open.ToString(),
                rows.Count(a => a.Status is AttendanceStatus.Present or AttendanceStatus.Late),
                rows.Count(a => a.Status == AttendanceStatus.Late),
                rows.Count(a => a.Status == AttendanceStatus.Absent),
                rows.Count(a => a.Status == AttendanceStatus.OnLeave),
                rows.Count,
                rows.Sum(a => a.OvertimeHours),
                fin?.FinalizedAtUtc, fin?.ReopenedAtUtc);
        }).ToList();
    }

    /// <summary>Bulk-correction of one employee-month's attendance counts from
    /// the Monthly Review page. The column semantics: "Present" is every worked
    /// day (a late arrival is still a worked day), and "Late" is how many of
    /// those worked days were late — a sub-count, never an extra day. So the
    /// manager asks for "Present 26, Late 2": 24 Present + 2 Late + 0 Absent +
    /// 0 Leave → 26 paid days, with the two late arrivals available for the
    /// minute-wise late deduction. The per-day records are reconciled so the
    /// month matches those totals — a record whose status is no longer wanted
    /// is switched to the surplus status or deleted, and empty days are filled
    /// in date order until every bucket is full. Only a non-finalized month is
    /// editable; the lock rules are identical to check-in/check-out/mark.</summary>
    public async Task<AttendanceReviewRowDto> UpdateMonthlyAsync(UpdateMonthlyAttendanceRequest request, CancellationToken ct = default)
    {
        if (request.PeriodMonth is < 1 or > 12) throw new AppException("Month must be between 1 and 12.");
        if (request.PresentDays < 0 || request.LateDays < 0 || request.AbsentDays < 0 || request.LeaveDays < 0)
            throw new AppException("Attendance counts cannot be negative.");
        if (request.LateDays > request.PresentDays)
            throw new AppException("Late days cannot exceed present days — being late still counts as a worked day.");

        var employee = await GetOwnedEmployeeAsync(request.EmployeeId, ct);
        var daysInMonth = DateTime.DaysInMonth(request.PeriodYear, request.PeriodMonth);
        var total = request.PresentDays + request.AbsentDays + request.LeaveDays;
        if (total > daysInMonth)
            throw new AppException($"The month has only {daysInMonth} days — the entered counts total {total}.");

        var periodStart = new DateOnly(request.PeriodYear, request.PeriodMonth, 1);
        var periodEnd = new DateOnly(request.PeriodYear, request.PeriodMonth, daysInMonth);
        await EnsureNotFinalizedAsync(employee.Id, periodEnd, ct);

        var existing = await _db.Attendances
            .Where(a => a.EmployeeId == employee.Id && a.AttendanceDate >= periodStart && a.AttendanceDate <= periodEnd && !a.IsDeleted)
            .OrderBy(a => a.AttendanceDate)
            .ToListAsync(ct);
        var byDate = existing.ToDictionary(a => a.AttendanceDate);

        // Ordered run of desired statuses: e.g. Present 26, Late 2, Absent 0,
        // Leave 0 → first 24 days Present, then 2 days Late, rest unmarked.
        var wanted = new List<AttendanceStatus>();
        for (var i = 0; i < request.PresentDays - request.LateDays; i++) wanted.Add(AttendanceStatus.Present);
        for (var i = 0; i < request.LateDays; i++) wanted.Add(AttendanceStatus.Late);
        for (var i = 0; i < request.AbsentDays; i++) wanted.Add(AttendanceStatus.Absent);
        for (var i = 0; i < request.LeaveDays; i++) wanted.Add(AttendanceStatus.OnLeave);
        var wantedByIndex = wanted.ToArray();
        var consumed = 0;

        var recordsToAdd = new List<Attendance>();
        var recordsToRemove = new List<Attendance>();
        for (var day = 1; day <= daysInMonth; day++)
        {
            var date = new DateOnly(request.PeriodYear, request.PeriodMonth, day);
            var target = consumed < wantedByIndex.Length ? wantedByIndex[consumed] : (AttendanceStatus?)null;
            consumed++;
            byDate.TryGetValue(date, out var record);

            if (target is null)
            {
                if (record is not null) recordsToRemove.Add(record);
                continue;
            }
            if (record is null)
            {
                recordsToAdd.Add(new Attendance
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employee.Id,
                    AttendanceDate = date,
                    Status = target.Value,
                });
                continue;
            }
            if (record.Status != target.Value)
            {
                record.Status = target.Value;
                // Check-in/out and overtime belong to the real working day —
                // keep them; only the verdict changes.
            }
        }

        _db.Attendances.RemoveRange(recordsToRemove);
        _db.Attendances.AddRange(recordsToAdd);
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Edited", "Workforce.Attendance", employee.Id,
            $"set {request.PeriodMonth:00}/{request.PeriodYear} attendance to Present {request.PresentDays}, " +
            $"Late {request.LateDays}, Absent {request.AbsentDays}, Leave {request.LeaveDays}", ct);

        return await BuildReviewRowAsync(employee.Id, request.PeriodMonth, request.PeriodYear, ct);
    }

    /// <summary>Builds a single monthly-review row for one employee — the same
    /// projection GetMonthlyReviewAsync computes for everyone.</summary>
    private async Task<AttendanceReviewRowDto> BuildReviewRowAsync(Guid employeeId, byte periodMonth, short periodYear, CancellationToken ct)
    {
        var start = new DateOnly(periodYear, periodMonth, 1);
        var end = start.AddMonths(1).AddDays(-1);
        var records = await _db.Attendances
            .Where(a => a.EmployeeId == employeeId && a.AttendanceDate >= start && a.AttendanceDate <= end && !a.IsDeleted)
            .ToListAsync(ct);
        var finance = await _db.AttendanceFinalizations.SingleOrDefaultAsync(
            f => f.EmployeeId == employeeId && f.PeriodMonth == periodMonth && f.PeriodYear == periodYear && !f.IsDeleted, ct);
        var employee = await GetOwnedEmployeeAsync(employeeId, ct);

        return new AttendanceReviewRowDto(
            employee.Id, employee.FullName,
            finance?.Status.ToString() ?? AttendanceFinalizationStatus.Open.ToString(),
            records.Count(a => a.Status is AttendanceStatus.Present or AttendanceStatus.Late),
            records.Count(a => a.Status == AttendanceStatus.Late),
            records.Count(a => a.Status == AttendanceStatus.Absent),
            records.Count(a => a.Status == AttendanceStatus.OnLeave),
            records.Count,
            records.Sum(a => a.OvertimeHours),
            finance?.FinalizedAtUtc, finance?.ReopenedAtUtc);
    }

    /// <summary>Verifies & locks one or more employee-months for payroll. Re-run
    /// on an already-finalized (or reopened) row simply re-locks it with fresh
    /// timestamps — finalisation is idempotent.</summary>
    public async Task<IReadOnlyList<AttendanceFinalizationDto>> FinalizeAsync(FinalizeAttendanceRequest request, CancellationToken ct = default)
    {
        if (request.PeriodMonth is < 1 or > 12) throw new AppException("Month must be between 1 and 12.");
        if (request.EmployeeIds.Count == 0) throw new AppException("Select at least one employee.");
        await EnsureCanApproveWorkforceAsync(ct);

        var ids = request.EmployeeIds.Distinct().ToList();
        var employees = await _db.Employees
            .Where(e => ids.Contains(e.Id) && e.CompanyId == _currentUser.CompanyId && !e.IsDeleted)
            .ToListAsync(ct);
        if (employees.Count != ids.Count)
            throw new AppException("One or more selected employees do not exist.");

        var now = DateTime.UtcNow;
        var existing = await _db.AttendanceFinalizations
            .Where(f => ids.Contains(f.EmployeeId) && f.PeriodMonth == request.PeriodMonth
                && f.PeriodYear == request.PeriodYear && !f.IsDeleted)
            .ToListAsync(ct);

        foreach (var employee in employees)
        {
            var row = existing.FirstOrDefault(f => f.EmployeeId == employee.Id);
            if (row is null)
            {
                row = new AttendanceFinalization
                {
                    CompanyId = _currentUser.CompanyId,
                    EmployeeId = employee.Id,
                    PeriodMonth = request.PeriodMonth,
                    PeriodYear = request.PeriodYear,
                    Status = AttendanceFinalizationStatus.Finalized,
                    FinalizedByUserId = _currentUser.UserId,
                    FinalizedAtUtc = now,
                    CreatedByUserId = _currentUser.UserId,
                };
                existing.Add(row);
                _db.AttendanceFinalizations.Add(row);
            }
            else
            {
                row.Status = AttendanceFinalizationStatus.Finalized;
                row.FinalizedByUserId = _currentUser.UserId;
                row.FinalizedAtUtc = now;
                row.ReopenedByUserId = null;
                row.ReopenedAtUtc = null;
                row.ReopenReason = null;
                row.ModifiedByUserId = _currentUser.UserId;
                row.ModifiedAtUtc = now;
            }
        }
        await _db.SaveChangesAsync(ct);

        return employees.OrderBy(e => e.FullName)
            .Select(e => ToFinalizationDto(existing.First(f => f.EmployeeId == e.Id), e.FullName))
            .ToList();
    }

    /// <summary>Unlocks a finalized employee-month. An approval-rights guard plus
    /// a required reason keeps reopenings accountable — the (who, when, why) stays
    /// on the row until the next finalise wipes it.</summary>
    public async Task<AttendanceFinalizationDto> ReopenAsync(ReopenAttendanceRequest request, CancellationToken ct = default)
    {
        if (request.PeriodMonth is < 1 or > 12) throw new AppException("Month must be between 1 and 12.");
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new AppException("A reason is required to reopen finalized attendance.");
        await EnsureCanApproveWorkforceAsync(ct);

        var row = await _db.AttendanceFinalizations
            .Include(f => f.Employee)
            .SingleOrDefaultAsync(f => f.EmployeeId == request.EmployeeId && f.PeriodMonth == request.PeriodMonth
                && f.PeriodYear == request.PeriodYear && f.CompanyId == _currentUser.CompanyId && !f.IsDeleted, ct)
            ?? throw new AppException("This employee's attendance has not been finalized for the month.");

        row.Status = AttendanceFinalizationStatus.Reopened;
        row.ReopenedByUserId = _currentUser.UserId;
        row.ReopenedAtUtc = DateTime.UtcNow;
        row.ReopenReason = request.Reason.Trim();
        row.ModifiedByUserId = _currentUser.UserId;
        row.ModifiedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return ToFinalizationDto(row, row.Employee.FullName);
    }

    /// <summary>Editing attendance for a month that has been verified & locked is
    /// rejected — the whole point of finalisation is that payroll can't silently
    /// change after the books are settled. Reopening is the only unlock.</summary>
    private async Task EnsureNotFinalizedAsync(Guid employeeId, DateOnly date, CancellationToken ct)
    {
        var isFinalized = await _db.AttendanceFinalizations.AnyAsync(
            f => f.EmployeeId == employeeId && f.PeriodMonth == (byte)date.Month && f.PeriodYear == (short)date.Year
                && f.Status == AttendanceFinalizationStatus.Finalized && !f.IsDeleted, ct);
        if (isFinalized)
            throw new AppException($"Attendance for {date:MM/yyyy} is finalized. Reopen the month to make changes.");
    }

    /// <summary>Reopening + finalising are verification actions, not data entry —
    /// they require the caller's role to hold approval rights on Workforce.</summary>
    private async Task EnsureCanApproveWorkforceAsync(CancellationToken ct)
    {
        var roleId = await _db.Users
            .Where(u => u.Id == _currentUser.UserId && u.CompanyId == _currentUser.CompanyId && u.IsActive && !u.IsDeleted)
            .Select(u => u.RoleId)
            .SingleOrDefaultAsync(ct);
        if (roleId == Guid.Empty)
            throw new AppException("Your account is not active.");

        var canApprove = await _db.RolePermissions.AnyAsync(
            p => p.RoleId == roleId && p.Feature == PermissionFeature.Attendance && p.CanApprove, ct);
        if (!canApprove)
            throw new AppException("Finalizing or reopening attendance requires approval rights on the Attendance page.");
    }

    private static AttendanceFinalizationDto ToFinalizationDto(AttendanceFinalization f, string employeeName) => new(
        f.EmployeeId, employeeName, f.PeriodMonth, f.PeriodYear, f.Status.ToString(),
        f.FinalizedByUserId, f.FinalizedAtUtc, f.ReopenedByUserId, f.ReopenedAtUtc, f.ReopenReason);

    /// <summary>Overtime is the extra time worked over the shift's standard
    /// hours. For a roster shift that's the SUM of its segments (a split
    /// 07–12 / 16–22 counts 11h, not the 15h envelope); for an employee's
    /// default shift it's the single Start→End block.</summary>
    private static decimal ComputeOvertimeHours(DateTime checkInUtc, DateTime checkOutUtc, decimal standardHours)
    {
        var workedHours = (decimal)(checkOutUtc - checkInUtc).TotalHours;
        if (standardHours <= 0) return 0m;
        var overtime = workedHours - standardHours;
        return overtime > 0 ? Math.Round(overtime, 2) : 0m;
    }

    private static decimal BlockHours(TimeOnly start, TimeOnly end)
        => Math.Round(Math.Max(0m, (decimal)(end - start).TotalHours), 2);

    /// <summary>First segment start of the day's roster shift, else the
    /// employee's own default shift start (what the late-grace check uses).</summary>
    private async Task<TimeOnly?> GetEffectiveShiftStartAsync(Guid employeeId, DateOnly date, CancellationToken ct)
    {
        var roster = await _db.Rosters
            .Include(r => r.Shift)
            .SingleOrDefaultAsync(r => r.EmployeeId == employeeId && r.RosterDate == date && !r.IsDeleted, ct);
        if (roster is not null)
            return roster.Shift.StartTime;

        var employee = await GetOwnedEmployeeAsync(employeeId, ct);
        return employee.ShiftStart;
    }

    /// <summary>The day's effective shift standard hours: the roster
    /// assignment when one exists for this employee+day, otherwise the
    /// employee's own default single block.</summary>
    private async Task<decimal> GetEffectiveStandardHoursAsync(Guid employeeId, DateOnly date, CancellationToken ct)
    {
        var roster = await _db.Rosters
            .Include(r => r.Shift).ThenInclude(s => s.Segments)
            .SingleOrDefaultAsync(r => r.EmployeeId == employeeId && r.RosterDate == date && !r.IsDeleted, ct);
        if (roster is not null)
            return roster.Shift.StandardHours;

        var employee = await GetOwnedEmployeeAsync(employeeId, ct);
        return employee.ShiftStart is { } s && employee.ShiftEnd is { } se ? BlockHours(s, se) : 0m;
    }

    private async Task<Employee> GetOwnedEmployeeAsync(Guid employeeId, CancellationToken ct)
    {
        var employee = await _db.Employees.SingleOrDefaultAsync(
            e => e.Id == employeeId && e.CompanyId == _currentUser.CompanyId && !e.IsDeleted, ct);
        return employee ?? throw new AppException("The selected employee does not exist.");
    }

    private async Task<Attendance> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var attendance = await _db.Attendances
            .Include(a => a.Employee)
            .SingleOrDefaultAsync(a => a.Id == id && a.Employee.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct);
        return attendance ?? throw new AppException("Attendance record not found.");
    }

    private static AttendanceDto ToDto(Attendance a) => new(
        a.Id, a.EmployeeId, a.Employee.FullName, a.AttendanceDate,
        a.CheckInAtUtc, a.CheckOutAtUtc, a.Status.ToString(), a.OvertimeHours);
}
