using MasterPOS.Application.Printing;

namespace MasterPOS.Api.Printing;

/// <summary>
/// One-shot boot recovery for CloudRelay installs (protocol §6.4): puts
/// abandoned in-flight rows back to Pending — Printing left behind by a
/// previous LocalQueue era (a mode switch), and Leased rows whose lease has
/// already expired. Registered ONLY when the drainer is not, because
/// BackgroundPrintService performs the same call itself at startup in
/// LocalQueue (byte-for-byte unchanged there).
///
/// Deliberately does NOT touch future-dated leases: their holder may still
/// be printing right now; expiry reclaims those on the agent's next poll.
/// </summary>
public sealed class PrintQueueRecoveryService(
    IServiceScopeFactory scopeFactory,
    ILogger<PrintQueueRecoveryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var jobs = scope.ServiceProvider.GetRequiredService<IPrintJobService>();
            await jobs.ResetInFlightAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutting down before the reset ran — the next boot gets it.
        }
        catch (Exception ex)
        {
            // Never take the host down over housekeeping: an unreset row is
            // reclaimed later anyway (expired lease → next poll; Printing →
            // the drainer if the mode flips back).
            logger.LogError(ex, "Print-queue boot recovery failed; in-flight rows will settle on the next pass.");
        }
    }
}
