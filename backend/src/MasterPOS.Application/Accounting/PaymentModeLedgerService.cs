using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Accounting;

/// <summary>Resolves the ledger account a payment mode should hit when a
/// journal auto-posts. Settings → Payment Modes lets the admin pin each
/// mode to a ChartOfAccount; when one is set it overrides the per-service
/// heuristic (Cash → Cash account, everything else → Bank / Cheques in
/// Hand / Sundry Debtors / Staff Credit, …). Only leaf accounts may be
/// pinned — exactly like the settings UI enforces — and a pointing FK
/// that somehow went stale falls back rather than crashing a sale.</summary>
public static class PaymentModeLedgerService
{
    public static async Task<ChartOfAccount> GetAccountAsync(
        MasterPosDbContext db, Guid companyId, string mode, ChartOfAccount fallback, CancellationToken ct)
    {
        var configuredId = await db.PaymentModeSettings.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.Code == mode && m.ChartOfAccountId != null)
            .Select(m => m.ChartOfAccountId)
            .FirstOrDefaultAsync(ct);
        if (configuredId is not { } accountId) return fallback;

        var account = await db.ChartOfAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == companyId, ct);
        return account is null or { IsGroup: true } ? fallback : account;
    }
}