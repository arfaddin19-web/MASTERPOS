using MasterPOS.Application.Sales;

namespace MasterPOS.Api.Sales;

/// <summary>Keeps the POS "Open orders" list free of abandoned drafts: every few
/// hours it cancels drafts (Open/OnHold) that were opened more than
/// "Orders:StaleOpenDays" ago (default 7, 0 = off), applying OrderService.CancelStaleDraftsAsync
/// -- the same guards a hand cancel gets (never an order with payments, never one whose
/// items the kitchen released/served, PartiallyPaid untouched), so the list only shows
/// work that is actually in flight.
///
/// Follows the "Background services and tenancy" rule (backend/README): no
/// ICurrentUserContext (it throws outside a request), the scope's tenant filter is
/// unscoped, and the sweep is deliberately install-wide on the same schedule for every
/// company -- exactly like PrintJobRetentionService. Failures are logged and retried
/// on the next tick; a bad sweep never takes the host down.</summary>
public sealed class StaleOpenOrderCleanupService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<StaleOpenOrderCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan FirstSweepDelay = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromHours(6);
    private static readonly int DefaultStaleDays = 7;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // First sweep shortly after boot (an upgrade should clear the existing
        // backlog without a support call), then on a fixed cadence.
        await Task.Delay(FirstSweepDelay, stoppingToken);
        using var timer = new PeriodicTimer(SweepInterval);

        do
        {
            try
            {
                var staleDays = configuration.GetValue("Orders:StaleOpenDays", DefaultStaleDays);
                if (staleDays <= 0)
                    continue; // 0 (or negative) switches the sweep off entirely.

                using (var scope = scopeFactory.CreateScope())
                {
                    var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
                    var cutoff = DateTime.UtcNow.AddDays(-staleDays);
                    var result = await orders.CancelStaleDraftsAsync(
                        cutoff, $"Stale draft auto-cancelled after {staleDays} days", stoppingToken);

                    // Logged on EVERY run (even zero) so operators can see the sweep
                    // is alive in the API log rather than trusting silence.
                    logger.LogInformation(
                        "Stale open-order sweep: {Cancelled} cancelled, {WithPayments} skipped (payments), {WithReleased} skipped (kitchen-released), cutoff {Days} day(s).{Orders}",
                        result.Cancelled, result.SkippedWithPayments, result.SkippedWithReleasedItems, staleDays,
                        result.Cancelled > 0 ? " Cancelled: " + string.Join(", ", result.CancelledOrderNumbers) + "." : string.Empty);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A failed sweep must never take the host down -- it retries next tick.
                logger.LogError(ex, "Stale open-order cleanup sweep failed.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
