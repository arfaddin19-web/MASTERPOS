using MasterPOS.Domain.Core;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Common;

/// <summary>
/// Single source of truth for resolving which fiscal year a document date
/// belongs to. Every numbered document (sales bills, purchase invoices and
/// returns, stock transfers/adjustments, opening stock) resolves its year
/// here against the company's Core.FiscalYears table — instead of the old
/// duplicated, inconsistent "83/84"-style guesswork formulas — so all
/// transaction numbers share one uniform fiscal-year label.
/// </summary>
public static class FiscalYearResolver
{
    /// <summary>Resolves the fiscal year containing <paramref name="date"/>.
    /// Date-range matching is authoritative; the marked IsCurrent year is used
    /// only as a fallback when the date lies outside every stored period.</summary>
    public static async Task<FiscalYear> ResolveAsync(
        MasterPosDbContext db, Guid companyId, DateOnly date, CancellationToken ct)
    {
        var fy = await db.FiscalYears
            .Where(f => f.CompanyId == companyId && !f.IsDeleted
                     && f.StartDate <= date && date <= f.EndDate)
            .OrderBy(f => f.StartDate)
            .FirstOrDefaultAsync(ct);

        if (fy is not null)
            return fy;

        fy = await db.FiscalYears
            .SingleOrDefaultAsync(f => f.CompanyId == companyId && f.IsCurrent && !f.IsDeleted, ct)
            ?? throw new AppException(
                $"No fiscal year is defined for {date:dd MMM yyyy}. " +
                "Add the year's start & end dates under Settings → Fiscal Year.");

        return fy;
    }

    /// <summary>The fiscal year considered "current" today.</summary>
    public static Task<FiscalYear> ResolveCurrentAsync(
        MasterPosDbContext db, Guid companyId, CancellationToken ct)
        => ResolveAsync(db, companyId, DateOnly.FromDateTime(DateTime.UtcNow), ct);
}