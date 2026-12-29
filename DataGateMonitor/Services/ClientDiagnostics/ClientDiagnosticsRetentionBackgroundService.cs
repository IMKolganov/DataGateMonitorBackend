using DataGateMonitor.Services.ClientDiagnostics;

namespace DataGateMonitor.Services.BackgroundServices;

/// <summary>
/// Periodically runs <see cref="IClientDiagnosticsRetentionService"/>. Disabled with ClientDiagnostics__Retention__CleanupEnabled=false.
/// A failing run is logged and retried on the next tick; it can never stop the host.
/// </summary>
public sealed class ClientDiagnosticsRetentionBackgroundService(
    IServiceScopeFactory scopeFactory,
    IClientDiagnosticsSettings settings,
    ILogger<ClientDiagnosticsRetentionBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceSafeAsync(stoppingToken);
                var minutes = Math.Max(1, settings.Current.Retention.RunIntervalMinutes);
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // normal shutdown
        }
    }

    internal async Task RunOnceSafeAsync(CancellationToken ct)
    {
        try
        {
            if (!settings.Current.Retention.CleanupEnabled)
                return;
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IClientDiagnosticsRetentionService>();
            await service.CleanupAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Client diagnostics retention run failed; will retry.");
        }
    }
}
