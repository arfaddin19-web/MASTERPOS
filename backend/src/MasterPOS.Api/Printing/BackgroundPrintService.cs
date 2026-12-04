using System.Collections.Concurrent;
using MasterPOS.Application.Printing;
using MasterPOS.Domain.Printing;
using MasterPOS.Printing;

namespace MasterPOS.Api.Printing;

/// <summary>Drains the persisted print queue and sends each slip to its
/// printer. Lives in the SAME process as the API — the deployment model is
/// one local server per client (backend/README), so the API process already
/// runs on the machine that owns the thermal printers.
///
/// Durability: everything that `POST /api/print` accepted is a row in
/// SQL Server (PrintJobs), so a power loss or an API restart never silently
/// drops a queued slip. On startup any job left mid-flight by a previous
/// process is re-queued and still prints.
///
/// Peak-hour behaviour: every phone punches into the same persisted queue,
/// so nothing is dropped; but slips must NEVER serialise across unrelated
/// printers (a busy bar printer on a Friday night would stall the kitchen).
/// Jobs are therefore dispatched to per-printer lanes — same printer stays
/// strictly ordered (two KOT slips can't interleave on one device),
/// different printers print in parallel. Each raw write is time-bounded so an
/// offline/busy device costs its own lane a few seconds instead of hanging
/// everything. Failures are logged (with a consecutive-failure streak) and
/// never crash the host.</summary>
public sealed class BackgroundPrintService(
    IServiceScopeFactory scopeFactory,
    RawPrinter raw,
    IConfiguration configuration,
    ILogger<BackgroundPrintService> logger) : BackgroundService
{
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan EmptyPollDelay = TimeSpan.FromMilliseconds(300);
    private const int BatchMax = 8;

    private static readonly byte[] Empty = [];

    // Buzzer commands that play before EVERY slip prints, fused into the same
    // single ESC/POS document as the slip itself (never a separate raw job —
    // a buzzer-only document on some firmwares feeds a stray blank line that
    // shows up as extra blank space in the previous KOT/BILL and a blank head
    // line on the next one). Decoding (override vs the built-in default)
    // lives in MasterPOS.Printing.Buzzer, shared with the Phase 3 agent so
    // both sides beep identically — see that class for the model notes.
    private readonly byte[] _buzzerBytes = Buzzer.Resolve(configuration["PrintJobs:BuzzerCommandHex"]);

    /// <summary>ESC d n line-feeds before the cut so the last printed row clears
    /// the cutter blade. Tune "PrintJobs:FeedLinesBeforeCut" for a printer
    /// whose head-to-cutter gap differs from the standard ~15mm.</summary>
    private readonly int _feedLines = Math.Clamp(
        configuration.GetValue<int?>("PrintJobs:FeedLinesBeforeCut") ?? 6, 0, 40);

    // One gate per physical printer serialises its jobs; jobs for other
    // printers do not wait on it. Lanes live as long as the host.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _consecutiveFailures = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Re-adopt anything a previous process died mid-way through (jobs
        // stuck in Printing). A job that fully delivered was marked Success
        // and is never re-sent.
        using (var startupScope = scopeFactory.CreateScope())
        {
            var jobs = startupScope.ServiceProvider.GetRequiredService<IPrintJobService>();
            await jobs.ResetInFlightAsync(stoppingToken);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<PendingPrintJob> batch;
            using (var pollScope = scopeFactory.CreateScope())
            {
                var jobs = pollScope.ServiceProvider.GetRequiredService<IPrintJobService>();
                batch = await jobs.FetchBatchAsync(BatchMax, stoppingToken);
            }

            foreach (var job in batch)
            {
                var gate = _gates.GetOrAdd(job.Printer, _ => new SemaphoreSlim(1, 1));
                _ = Task.Run(() => DeliverAsync(job, gate, stoppingToken), stoppingToken);
            }

            if (batch.Count == 0)
                await Task.Delay(EmptyPollDelay, stoppingToken);
        }
    }

    private async Task DeliverAsync(PendingPrintJob job, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            for (var copy = 1; copy <= Math.Max(job.Copies, 1); copy++)
            {
                // The buzzer rides INSIDE this one document (before the slip text) and an
                // optional payment QR is rasterised into the same bytes (after the
                // text), so there is exactly one raw job per slip and no separate
                // image job to nudge a stray blank line.
                var bytes = EsccPos.Compose(job.Text, job.Cut, _buzzerBytes, _feedLines, job.QrPayload);
                await Task.Run(() => raw.SendRaw(job.Printer, job.DocName, bytes), ct)
                    .WaitAsync(WriteTimeout, ct);
            }

            using (var scope = scopeFactory.CreateScope())
            {
                var jobs = scope.ServiceProvider.GetRequiredService<IPrintJobService>();
                await jobs.MarkSuccessAsync(job.Id, ct);
            }
            _consecutiveFailures[job.Printer] = 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Host shutting down — the row stays Printing and the startup
            // reset on the next launch re-queues it. Nothing to mark.
        }
        catch (Exception ex)
        {
            var streak = _consecutiveFailures.AddOrUpdate(job.Printer, 1, (_, v) => v + 1);
            logger.LogError(ex, "Print job to \"{Printer}\" failed ({Doc}) — {Streak} consecutive failure(s).",
                job.Printer, job.DocName, streak);

            using (var scope = scopeFactory.CreateScope())
            {
                var jobs = scope.ServiceProvider.GetRequiredService<IPrintJobService>();
                await jobs.MarkFailedAsync(job.Id, streak, ex.Message, CancellationToken.None);
            }
        }
        finally
        {
            gate.Release();
        }
    }
}