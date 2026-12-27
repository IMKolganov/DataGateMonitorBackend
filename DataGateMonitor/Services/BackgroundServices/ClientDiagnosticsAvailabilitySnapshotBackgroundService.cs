using DataGateMonitor.Services.ClientDiagnostics;

namespace DataGateMonitor.Services.BackgroundServices;

/// <summary>
/// Periodically records server-availability snapshots for diagnostics analytics. Runs only while diagnostics are enabled; a failing
/// run is logged and retried on the next tick. It only reads VpnServers: existing monitoring is not touched.
/// </summary>
public sealed class ClientDiagnosticsAvailabilitySnapshotBackgroundService(
    IServiceScopeFactory scopeFactory,
    IClientDiagnosticsSettings settings,
    ILogger<ClientDiagnosticsAvailabilitySnapshotBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceSafeAsync(stoppingToken);
                await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, settings.Current.Availability.SnapshotIntervalMinutes)), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // normal shutdown
        }
    }

    internal async Task<int> RunOnceSafeAsync(CancellationToken ct)
    {
        try
        {
            var o = settings.Current;
            if (!o.Enabled || !o.Availability.SnapshotEnabled)
                return 0;
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IClientDiagnosticsAvailabilitySnapshotService>();
            return await service.RecordAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Client diagnostics availability snapshot failed; will retry.");
            return 0;
        }
    }
}
