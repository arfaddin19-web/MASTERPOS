using MasterPOS.Application.Common;
using MasterPOS.Domain.Workforce;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Workforce;

public class ShiftRosterService : IShiftRosterService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public ShiftRosterService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    // ---- Shift definitions ----

    public async Task<IReadOnlyList<ShiftDefinitionDto>> ListShiftsAsync(CancellationToken ct = default)
    {
        var shifts = await _db.ShiftDefinitions
            .Include(s => s.Segments)
            .Where(s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted)
            .OrderBy(s => s.StartTime)
            .ToListAsync(ct);
        return shifts.Select(ToDto).ToList();
    }

    public async Task<ShiftDefinitionDto> CreateShiftAsync(UpsertShiftRequest request, CancellationToken ct = default)
    {
        var segments = ValidateShift(request);
        var shift = new ShiftDefinition
        {
            CompanyId = _currentUser.CompanyId,
            Name = request.Name.Trim(),
            StartTime = segments.First().StartTime,
            EndTime = segments.Last().EndTime,
            IsActive = request.IsActive,
        };
        foreach (var segment in segments)
            shift.Segments.Add(ToEntity(shift, segment));
        _db.ShiftDefinitions.Add(shift);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedShiftAsync(shift.Id, ct));
    }

    public async Task<ShiftDefinitionDto> UpdateShiftAsync(Guid id, UpsertShiftRequest request, CancellationToken ct = default)
    {
        var segments = ValidateShift(request);
        var shift = await GetOwnedShiftAsync(id, ct);
        shift.Name = request.Name.Trim();
        shift.StartTime = segments.First().StartTime;
        shift.EndTime = segments.Last().EndTime;
        shift.IsActive = request.IsActive;

        _db.ShiftSegments.RemoveRange(shift.Segments);
        shift.Segments.Clear();
        foreach (var segment in segments)
            shift.Segments.Add(ToEntity(shift, segment));
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedShiftAsync(shift.Id, ct));
    }

    public async Task DeleteShiftAsync(Guid id, CancellationToken ct = default)
    {
        var shift = await GetOwnedShiftAsync(id, ct);
        var inUse = await _db.Rosters.AnyAsync(r => r.ShiftId == shift.Id && !r.IsDeleted, ct);
        if (inUse)
            throw new AppException("This shift is assigned in the roster — reassign those days before deleting it.");
        shift.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    // ---- Roster ----

    public async Task<RosterDto> AssignAsync(AssignRosterRequest request, CancellationToken ct = default)
    {
        var employee = await GetOwnedEmployeeAsync(request.EmployeeId, ct);
        var shift = await GetOwnedShiftAsync(request.ShiftId, ct);

        var roster = await _db.Rosters.SingleOrDefaultAsync(
            r => r.EmployeeId == employee.Id && r.RosterDate == request.RosterDate && !r.IsDeleted, ct);
        if (roster is null)
        {
            roster = new Roster
            {
                CompanyId = _currentUser.CompanyId,
                EmployeeId = employee.Id,
                ShiftId = shift.Id,
                RosterDate = request.RosterDate,
            };
            _db.Rosters.Add(roster);
        }
        else
        {
            roster.ShiftId = shift.Id;
        }
        await _db.SaveChangesAsync(ct);

        return new RosterDto(roster.Id, employee.Id, employee.FullName, shift.Id, shift.Name, shift.StartTime, shift.EndTime, request.RosterDate);
    }

    public async Task<int> BulkAssignAsync(BulkAssignRosterRequest request, CancellationToken ct = default)
    {
        if (request.ToDate < request.FromDate)
            throw new AppException("The 'to' date can't be before the 'from' date.");
        if (request.EmployeeIds.Count == 0)
            throw new AppException("Select at least one employee.");
        if (request.ToDate.DayNumber - request.FromDate.DayNumber > 30)
            throw new AppException("Apply a roster in blocks of at most 31 days.");

        var shift = await GetOwnedShiftAsync(request.ShiftId, ct);
        var ownedEmployees = await _db.Employees
            .Where(e => request.EmployeeIds.Contains(e.Id) && e.CompanyId == _currentUser.CompanyId && !e.IsDeleted)
            .Select(e => e.Id)
            .ToListAsync(ct);

        var dates = Enumerable.Range(0, (request.ToDate.DayNumber - request.FromDate.DayNumber) + 1)
            .Select(d => request.FromDate.AddDays(d))
            .ToList();

        var existing = await _db.Rosters
            .Where(r => ownedEmployees.Contains(r.EmployeeId) && r.RosterDate >= request.FromDate &&
                r.RosterDate <= request.ToDate && !r.IsDeleted)
            .ToListAsync(ct);
        var byKey = existing.ToDictionary(r => (r.EmployeeId, r.RosterDate));

        var added = 0;
        foreach (var employeeId in ownedEmployees)
        {
            foreach (var date in dates)
            {
                if (byKey.TryGetValue((employeeId, date), out var row))
                {
                    if (row.ShiftId == shift.Id) continue;
                    row.ShiftId = shift.Id;
                }
                else
                {
                    _db.Rosters.Add(new Roster
                    {
                        CompanyId = _currentUser.CompanyId,
                        EmployeeId = employeeId,
                        ShiftId = shift.Id,
                        RosterDate = date,
                    });
                    added++;
                }
            }
        }
        await _db.SaveChangesAsync(ct);
        return added + existing.Count;
    }

    public async Task DeleteAsync(Guid employeeId, DateOnly rosterDate, CancellationToken ct = default)
    {
        var roster = await _db.Rosters.SingleOrDefaultAsync(
            r => r.EmployeeId == employeeId && r.RosterDate == rosterDate && !r.IsDeleted &&
                r.Employee.CompanyId == _currentUser.CompanyId, ct);
        if (roster is null) throw new AppException("No roster row for that employee on that day.");
        roster.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RosterDto>> ListRosterAsync(
        DateOnly fromDate, DateOnly toDate, Guid? employeeId = null, CancellationToken ct = default)
    {
        if (toDate < fromDate)
            throw new AppException("The 'to' date can't be before the 'from' date.");

        var query = _db.Rosters
            .Include(r => r.Employee)
            .Include(r => r.Shift)
            .Where(r => r.Employee.CompanyId == _currentUser.CompanyId && !r.IsDeleted &&
                r.RosterDate >= fromDate && r.RosterDate <= toDate);
        if (employeeId is { } e) query = query.Where(r => r.EmployeeId == e);

        var rows = await query.OrderBy(r => r.RosterDate).ThenBy(r => r.Employee.FullName).ToListAsync(ct);
        return rows.Select(r => new RosterDto(r.Id, r.EmployeeId, r.Employee.FullName, r.ShiftId, r.Shift.Name,
    r.Shift.StartTime, r.Shift.EndTime, r.RosterDate)).ToList();
    }

    // ---- helpers ----

    /// <summary>Validates the request's segments and returns them in display
    /// order (sequence 1..n). Every shift has at least one segment; segments
    /// can't overlap (the gap IS the break), and each must end after it
    /// starts.</summary>
    private static List<ShiftSegmentDto> ValidateShift(UpsertShiftRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new AppException("Shift name is required.");
        if (request.Segments is null || request.Segments.Count == 0)
            throw new AppException("Add at least one working block (segment) to the shift.");

        var ordered = request.Segments
            .OrderBy(s => s.Sequence)
            .Select((s, i) => new ShiftSegmentDto(i + 1, s.StartTime, s.EndTime))
            .ToList();

        foreach (var segment in ordered)
        {
            if (segment.EndTime <= segment.StartTime)
                throw new AppException($"Segment {segment.StartTime:hh\\:mm}–{segment.EndTime:hh\\:mm} must end after it starts.");
        }
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].StartTime < ordered[i - 1].EndTime)
                throw new AppException($"Break needs time between segments — segment {ordered[i].StartTime:hh\\:mm} starts before the previous one ends.");
        }
        return ordered;
    }

    private static ShiftSegment ToEntity(ShiftDefinition shift, ShiftSegmentDto segment) => new()
    {
        Shift = shift,
        Sequence = segment.Sequence,
        StartTime = segment.StartTime,
        EndTime = segment.EndTime,
    };

    private async Task<ShiftDefinition> GetOwnedShiftAsync(Guid id, CancellationToken ct)
    {
        var shift = await _db.ShiftDefinitions
            .Include(s => s.Segments)
            .SingleOrDefaultAsync(s => s.Id == id && s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct);
        return shift ?? throw new AppException("Shift not found.");
    }

    private async Task<Employee> GetOwnedEmployeeAsync(Guid employeeId, CancellationToken ct)
    {
        var employee = await _db.Employees.SingleOrDefaultAsync(
            e => e.Id == employeeId && e.CompanyId == _currentUser.CompanyId && !e.IsDeleted, ct);
        return employee ?? throw new AppException("The selected employee does not exist.");
    }

    private static ShiftDefinitionDto ToDto(ShiftDefinition s) =>
        new(s.Id, s.Name, s.StartTime, s.EndTime, s.IsActive,
            s.Segments.OrderBy(x => x.Sequence).Select(x => new ShiftSegmentDto(x.Sequence, x.StartTime, x.EndTime)).ToList(),
            s.StandardHours);
}