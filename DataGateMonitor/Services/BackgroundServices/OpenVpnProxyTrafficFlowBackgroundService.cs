using DataGateMonitor.DataBase.Services.Query.VpnServerTable;
using DataGateMonitor.Services.DataGateOpenVpnManager.OpenVpnProxy;
using DataGateMonitor.SharedModels.Enums;

namespace DataGateMonitor.Services.BackgroundServices;

public sealed class OpenVpnProxyTrafficFlowBackgroundService(
    ILogger<OpenVpnProxyTrafficFlowBackgroundService> logger,
    IOpenVpnProxyTrafficFlowClientFactory trafficFlowClientFactory,
    IOpenVpnProxyTrafficFlowSupportChecker supportChecker,
    IServiceScopeFactory scopeFactory) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("OpenVpnProxyTrafficFlowBackgroundService started");

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                using var scope = scopeFactory.CreateScope();
                var openVpnOverviewQuery = scope.ServiceProvider.GetRequiredService<IVpnServerQueryService>();
                var servers = await openVpnOverviewQuery.GetAll(ct: cancellationToken);
                servers = servers
                    .Where(x => !x.IsDisable && x.ServerType is VpnServerType.OpenVpn or VpnServerType.Xray)
                    .ToList();

                foreach (var server in servers)
                {
                    try
                    {
                        if (!await supportChecker.ShouldListenAsync(server, cancellationToken))
                        {
                            trafficFlowClientFactory.Remove(server.Id);
                            continue;
                        }

                        var client = trafficFlowClientFactory.Create(server);
                        await client.StartListeningAsync(cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Failed to start proxy traffic flow listener for server {ServerId}", server.Id);
                    }
                }

                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("OpenVpnProxyTrafficFlowBackgroundService stopping...");
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Unhandled error in OpenVpnProxyTrafficFlowBackgroundService");
            throw;
        }
    }
}
