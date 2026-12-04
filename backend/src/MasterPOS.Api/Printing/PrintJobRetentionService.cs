using MasterPOS.Application.Printing;

namespace MasterPOS.Api.Printing;

/// <summary>Boundary against PrintJobs growing without limit: once a job is
/// Success or Failed its row is pure bookkeeping, so a daily sweep deletes
/// anything that finished more than "PrintJobs:RetentionDays" ago (default
/// 30). Runs on its own timer in the same process as the print worker — a
/// row that is still Pending or Printing is never touched.</summary>
public sealed class PrintJobRetentionService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<PrintJobRetentionService> logger) : BackgroundService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromHours(24);
    private static readonly int DefaultRetentionDays = 30;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // First sweep shortly after startup, then once a day.
        await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken);
        using var timer = new PeriodicTimer(SweepInterval);

        do
        {
            try
            {
                var retentionDays = configuration.GetValue("PrintJobs:RetentionDays", DefaultRetentionDays);
                if (retentionDays <= 0)
                    continue;

                using (var scope = scopeFactory.CreateScope())
                {
                    var jobs = scope.ServiceProvider.GetRequiredService<IPrintJobService>();
                    var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
                    var deleted = await jobs.PurgeCompletedAsync(cutoff, stoppingToken);
                    if (deleted > 0)
                        logger.LogInformation("Pruned {Count} completed print job(s) older than {Days} day(s).", deleted, retentionDays);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A failed sweep must never take the host down — it retries
                // on the next 24h tick.
                logger.LogError(ex, "PrintJobs retention sweep failed.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}