using DataGateMonitor.Services.Api.MobileCrashIngest;

namespace DataGateMonitor.Services.BackgroundServices;

/// <summary>
/// Repairs crash reports stored as "failed" once per start, so parser fixes reach old rows.
/// A failing run is logged and left for the next start; it can never stop the host.
/// </summary>
public sealed class CrashReportReparseBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<CrashReportReparseBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<ICrashReportReparseService>();
            var repaired = await service.ReparseFailedAsync(stoppingToken);
            if (repaired > 0)
                logger.LogInformation("Re-parsed {Count} crash reports that had failed before.", repaired);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // normal shutdown
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Crash report re-parse failed; will retry on next start.");
        }
    }
}
