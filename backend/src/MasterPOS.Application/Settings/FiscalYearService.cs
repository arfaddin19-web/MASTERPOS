using MasterPOS.Application.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Settings;

public interface IFiscalYearService
{
    Task<IReadOnlyList<FiscalYearDto>> GetAsync(CancellationToken ct = default);
    Task<FiscalYearDto> CreateAsync(CreateFiscalYearRequest request, CancellationToken ct = default);
    Task<FiscalYearDto> UpdateAsync(Guid id, UpdateFiscalYearRequest request, CancellationToken ct = default);
    Task<FiscalYearDto> SetCurrentAsync(Guid id, CancellationToken ct = default);
    Task RemoveAsync(Guid id, CancellationToken ct = default);
}

/// <summary>
/// Manages the company's fiscal-year periods. Every numbered document —
/// sales bills, purchase invoices &amp; returns, stock transfers/adjustments,
/// opening stock — resolves its "83/84"-style label against the period defined
/// here, so all transaction numbers share one uniform fiscal year and each
/// year's serials start from 1.
/// </summary>
public class FiscalYearService : IFiscalYearService
{
    private static readonly DateOnly LegacyCurrentStart = new(2026, 7, 17);
    private static readonly DateOnly LegacyCurrentEnd = new(2027, 7, 16);

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public FiscalYearService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<IReadOnlyList<FiscalYearDto>> GetAsync(CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return await _db.FiscalYears
            .Where(f => f.CompanyId == _currentUser.CompanyId && !f.IsDeleted)
            .OrderBy(f => f.StartDate)
            .Select(f => new FiscalYearDto(
                f.Id, f.Label, f.StartDate, f.EndDate,
                f.StartDate <= today && today <= f.EndDate, f.IsCurrent))
            .ToListAsync(ct);
    }

    /// <summary>Ensures the two standard fiscal years exist for a company that
    /// has none (fresh DB rows after a clean setup where migrations already
    /// seeded them, or an older database created before migrations ran).</summary>
    public async Task EnsureStandardYearsAsync(Guid companyId, CancellationToken ct)
    {
        bool any = await _db.FiscalYears.AnyAsync(f => f.CompanyId == companyId && !f.IsDeleted, ct);
        if (any)
            return;

        _db.FiscalYears.Add(new FiscalYear
        {
            CompanyId = companyId,
            Label = "83/84",
            StartDate = LegacyCurrentStart,
            EndDate = LegacyCurrentEnd,
            IsCurrent = true,
        });
        _db.FiscalYears.Add(new FiscalYear
        {
            CompanyId = companyId,
            Label = "84/85",
            StartDate = new DateOnly(2027, 7, 17),
            EndDate = new DateOnly(2028, 7, 16),
            IsCurrent = false,
        });
        await _db.SaveChangesAsync(ct);
    }

    public async Task<FiscalYearDto> CreateAsync(CreateFiscalYearRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        Validate(request.Label, request.StartDate, request.EndDate);

        if (await _db.FiscalYears.AnyAsync(f => f.CompanyId == companyId && !f.IsDeleted && f.Label == request.Label, ct))
            throw new AppException($"A fiscal year labelled '{request.Label}' already exists.");
        if (await OverlapsAsync(companyId, request.StartDate, request.EndDate, null, ct))
            throw new AppException("This period overlaps an existing fiscal year.");

        if (request.IsCurrent)
            await ClearCurrent(companyId, ct);

        var fy = new FiscalYear
        {
            CompanyId = companyId,
            Label = request.Label.Trim(),
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            IsCurrent = request.IsCurrent,
        };
        _db.FiscalYears.Add(fy);
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Created", "Settings.FiscalYear", companyId,
            $"created fiscal year {fy.Label}", ct);
        return ToDto(fy);
    }

    public async Task<FiscalYearDto> UpdateAsync(Guid id, UpdateFiscalYearRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        var fy = await GetOwnedAsync(id, companyId, ct);
        Validate(request.Label, request.StartDate, request.EndDate);

        if (await _db.FiscalYears.AnyAsync(f => f.CompanyId == companyId && !f.IsDeleted && f.Id != id && f.Label == request.Label, ct))
            throw new AppException($"A fiscal year labelled '{request.Label}' already exists.");
        if (await OverlapsAsync(companyId, request.StartDate, request.EndDate, id, ct))
            throw new AppException("This period overlaps an existing fiscal year.");

        if (request.IsCurrent && !fy.IsCurrent)
            await ClearCurrent(companyId, ct);

        fy.Label = request.Label.Trim();
        fy.StartDate = request.StartDate;
        fy.EndDate = request.EndDate;
        fy.IsCurrent = request.IsCurrent;

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Updated", "Settings.FiscalYear", companyId,
            $"updated fiscal year {fy.Label}", ct);
        return ToDto(fy);
    }

    public async Task<FiscalYearDto> SetCurrentAsync(Guid id, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        var fy = await GetOwnedAsync(id, companyId, ct);
        await ClearCurrent(companyId, ct);
        fy.IsCurrent = true;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Updated", "Settings.FiscalYear", companyId,
            $"marked fiscal year {fy.Label} as current", ct);
        return ToDto(fy);
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        var fy = await GetOwnedAsync(id, companyId, ct);

        var inUse = await _db.BillSerialCounters.AnyAsync(
            c => c.FiscalYearId == id && !c.IsDeleted, ct);
        if (inUse)
            throw new AppException($"Fiscal year {fy.Label} already has numbered documents and cannot be deleted.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (fy.StartDate <= today && today <= fy.EndDate)
        {
            var count = await _db.FiscalYears.CountAsync(
                f => f.CompanyId == companyId && !f.IsDeleted, ct);
            if (count <= 1)
                throw new AppException("Cannot delete the only fiscal year. Add a new year first.");
        }

        fy.IsDeleted = true;
        fy.IsCurrent = false;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Deleted", "Settings.FiscalYear", companyId,
            $"deleted fiscal year {fy.Label}", ct);
    }

    private static void Validate(string label, DateOnly start, DateOnly end)
    {
        if (string.IsNullOrWhiteSpace(label))
            throw new AppException("Fiscal year label is required.");
        if (end < start)
            throw new AppException("The fiscal year's end date must be on or after its start date.");
    }

    private async Task<bool> OverlapsAsync(Guid companyId, DateOnly start, DateOnly end, Guid? excludeId, CancellationToken ct)
        => await _db.FiscalYears.AnyAsync(
            f => f.CompanyId == companyId && !f.IsDeleted && f.Id != excludeId
              && f.StartDate <= end && start <= f.EndDate, ct);

    private async Task ClearCurrent(Guid companyId, CancellationToken ct)
    {
        var rows = await _db.FiscalYears
            .Where(f => f.CompanyId == companyId && f.IsCurrent && !f.IsDeleted)
            .ToListAsync(ct);
        foreach (var r in rows)
            r.IsCurrent = false;
    }

    private async Task<FiscalYear> GetOwnedAsync(Guid id, Guid companyId, CancellationToken ct)
        => await _db.FiscalYears.SingleOrDefaultAsync(f => f.Id == id && f.CompanyId == companyId && !f.IsDeleted, ct)
           ?? throw new AppException("Fiscal year not found.");

    private static FiscalYearDto ToDto(FiscalYear f)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return new FiscalYearDto(f.Id, f.Label, f.StartDate, f.EndDate,
            f.StartDate <= today && today <= f.EndDate, f.IsCurrent);
    }
}