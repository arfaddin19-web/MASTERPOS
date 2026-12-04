using MasterPOS.Application.Common;
using MasterPOS.Domain.Printing;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Printing;

public class PrintJobService : IPrintJobService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public PrintJobService(MasterPosDbContext db, ICurrentUserContext currentUser)
        => (_db, _currentUser) = (db, currentUser);

    public async Task EnqueueAsync(PendingPrintJob job, CancellationToken ct = default)
    {
        // TENANCY (Phase 1): the queue is a root table, so ownership is stamped
        // HERE rather than taken from the payload — the client cannot choose
        // which company a slip lands in. EnqueueAsync is the queue's only
        // write path and its only caller is PrintController.Submit (an
        // authenticated request), so reading the caller's claim is safe.
        //
        // ICurrentUserContext throws InvalidOperationException outside a
        // request or when the token carries no companyId claim. That is a
        // REJECTED REQUEST (the Api layer maps AppException to 4xx), not a
        // server fault — and it must never reach SaveChanges, or a job with a
        // Guid.Empty owner would be written that no tenant filter can ever
        // match: a slip queued into the void.
        Guid companyId;
        try
        {
            companyId = _currentUser.CompanyId;
        }
        catch (InvalidOperationException ex)
        {
            throw new AppException($"Cannot queue a print job without an owning company. {ex.Message}");
        }

        if (companyId == Guid.Empty)
            throw new AppException("Cannot queue a print job without an owning company.");

        job.CompanyId = companyId;

        // PHASE 3 branch stamp (PRINT-AGENT-PROTOCOL §7.2): the frontend
        // enqueues the Windows printer name (resolveWindowsPrinter returns
        // Printer.ConnectionInfo), so the Printers master row that owns that
        // name also owns the branch the slip must be routed to. The lookup
        // prefers ConnectionInfo (what was actually sent); a name no master
        // row claims — or one claimed by TWO branches (same Windows name on
        // both) — stamps NULL = branch-agnostic: any branch agent of this
        // company may take it, routed by printer name alone. Deliberately
        // never a guess from ambient context: ICurrentUserContext carries no
        // branch, and the caller's default branch is often NOT the branch
        // that owns the printer.
        if (job.BranchId is null && !string.IsNullOrWhiteSpace(job.Printer))
        {
            var printerName = job.Printer.Trim();
            var owners = await _db.Printers
                .Where(p => p.CompanyId == companyId && !p.IsDeleted && p.ConnectionInfo == printerName)
                .Select(p => p.BranchId)
                .Distinct()
                .Take(2)
                .ToListAsync(ct);
            if (owners.Count == 1)
                job.BranchId = owners[0];
        }

        _db.PrintJobs.Add(job);
        await _db.SaveChangesAsync(ct);
    }

    // NOTE: everything below runs from BackgroundPrintService /
    // PrintJobRetentionService — background scopes with NO HTTP context.
    // They deliberately do NOT touch ICurrentUserContext: the drainer must
    // see every company's jobs on this machine (Phase 1 keeps them
    // tenant-blind; Phase 3's print agent replaces the drain with a
    // per-company pull). Reading the user context here would throw.

    public async Task<IReadOnlyList<PendingPrintJob>> FetchBatchAsync(int max, CancellationToken ct = default)
    {
        var jobs = await _db.PrintJobs
            .Where(j => j.Status == PrintJobStatus.Pending)
            .OrderBy(j => j.CreatedAtUtc)
            .Take(max)
            .ToListAsync(ct);

        foreach (var job in jobs)
            job.Status = PrintJobStatus.Printing;
        if (jobs.Count > 0)
            await _db.SaveChangesAsync(ct);

        return jobs;
    }

    public async Task MarkSuccessAsync(Guid id, CancellationToken ct = default)
    {
        var job = await _db.PrintJobs.SingleOrDefaultAsync(j => j.Id == id, ct);
        if (job is null) return;

        job.Status = PrintJobStatus.Success;
        job.ConsecutiveFailures = 0;
        job.CompletedAtUtc = DateTime.UtcNow;
        job.LastError = null;
        await _db.SaveChangesAsync(ct);
    }

    public async Task MarkFailedAsync(Guid id, int consecutiveFailures, string? error, CancellationToken ct = default)
    {
        var job = await _db.PrintJobs.SingleOrDefaultAsync(j => j.Id == id, ct);
        if (job is null) return;

        job.Status = PrintJobStatus.Failed;
        job.ConsecutiveFailures = consecutiveFailures;
        job.CompletedAtUtc = DateTime.UtcNow;
        job.LastError = error;
        await _db.SaveChangesAsync(ct);
    }

    public async Task ResetInFlightAsync(CancellationToken ct = default)
    {
        // Two flavours of abandoned work, both put back to Pending
        // (PRINT-AGENT-PROTOCOL §6.4):
        //  - Printing  — the on-prem drainer died mid-delivery (original
        //                behaviour, unchanged);
        //  - Leased with an EXPIRED lease — the agent that held it is gone;
        //                a FUTURE lease is deliberately left alone, its
        //                holder may still be printing (it re-leases or acks
        //                on reconnect; the agent's dedup store prevents a
        //                reprint of anything it already spooled).
        var now = DateTime.UtcNow;
        var stuck = await _db.PrintJobs.Where(j =>
            j.Status == PrintJobStatus.Printing ||
            (j.Status == PrintJobStatus.Leased && j.LeasedUntilUtc < now)).ToListAsync(ct);
        foreach (var job in stuck)
        {
            job.Status = PrintJobStatus.Pending;
            job.LeasedBy = null;
            job.LeasedUntilUtc = null;
        }
        if (stuck.Count > 0)
            await _db.SaveChangesAsync(ct);
    }

    public async Task<int> PurgeCompletedAsync(DateTime olderThanUtc, CancellationToken ct = default)
    {
        return await _db.PrintJobs
            .Where(j => j.CompletedAtUtc != null && j.CompletedAtUtc < olderThanUtc)
            .ExecuteDeleteAsync(ct);
    }
}