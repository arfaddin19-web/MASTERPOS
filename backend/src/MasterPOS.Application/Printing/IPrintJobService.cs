using MasterPOS.Domain.Printing;

namespace MasterPOS.Application.Printing;

/// <summary>Database-backed print queue — the durable home for slips that the
/// in-memory Channel never provided. The API enqueues, the background worker
/// pulls oldest-first and marks each row as it goes, so nothing that was
/// accepted by <c>POST /api/print</c> is ever lost to a restart or crash.</summary>
public interface IPrintJobService
{
    /// <summary>A new slip ready for delivery.</summary>
    Task EnqueueAsync(PendingPrintJob job, CancellationToken ct = default);

    /// <summary>Claims up to <paramref name="max"/> oldest pending jobs, marking
    /// them <see cref="PrintJobStatus.Printing"/> so a restart mid-flight can
    /// tell finished work from abandoned work.</summary>
    Task<IReadOnlyList<PendingPrintJob>> FetchBatchAsync(int max, CancellationToken ct = default);

    Task MarkSuccessAsync(Guid id, CancellationToken ct = default);

    Task MarkFailedAsync(Guid id, int consecutiveFailures, string? error, CancellationToken ct = default);

    /// <summary>Runs once on worker startup: any job stuck in-flight —
    /// Printing (the previous drainer died mid-delivery) or Leased with an
    /// EXPIRED lease (the holding agent is gone) — is put back in Pending so
    /// it still prints; a future lease is left to its holder. A job that
    /// fully delivered is never re-sent. Called by the drainer (LocalQueue)
    /// and by PrintQueueRecoveryService at boot (CloudRelay), so a
    /// PrintJobs:Mode switch can never strand a row (protocol §6.4).</summary>
    Task ResetInFlightAsync(CancellationToken ct = default);

    /// <summary>Deletes completed or failed jobs that finished before
    /// <paramref name="olderThanUtc"/> — the queue is only for work still in
    /// flight, and without this sweep PrintJobs would grow forever. Returns
    /// the number of rows removed.</summary>
    Task<int> PurgeCompletedAsync(DateTime olderThanUtc, CancellationToken ct = default);
}