using Mapster;
using Microsoft.AspNetCore.SignalR;
using DataGateMonitor.DataBase.Services.Query.VpnServerTable;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Hubs;
using DataGateMonitor.Services.BackgroundServices.Interfaces;
using DataGateMonitor.Services.Cache;
using DataGateMonitor.Services.VpnAccess;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Responses;

namespace DataGateMonitor.Hubs.BackgroundService;

public sealed class OpenVpnStatusStreamPublisher(
    IHubContext<OpenVpnStatusHub> hubContext,
    IOpenVpnBackgroundService openVpnBackgroundService,
    IServiceScopeFactory scopeFactory,
    IConnectedClientsCounterStore connectedClientsCounterStore,
    ILogger<OpenVpnStatusStreamPublisher> logger)
    : Microsoft.Extensions.Hosting.BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var rawStatuses = openVpnBackgroundService.GetStatus();

                var statuses = rawStatuses.Values
                    .Select(x => x.Adapt<ServiceStatusResponse>())
                    .ToList();

                var serverIds = statuses
                    .Select(s => s.ServiceStatus.VpnServerId)
                    .Where(id => id > 0)
                    .Distinct()
                    .ToArray();
                var connectedFromRedis = await connectedClientsCounterStore.GetManyAsync(serverIds, stoppingToken);

                using var scope = scopeFactory.CreateScope();
                var openVpnServerOverviewQuery = scope.ServiceProvider.GetRequiredService<IVpnServerOverviewQuery>();

                var onlineFlags = await openVpnServerOverviewQuery.GetOnlineFlagsAsync(serverIds, stoppingToken);
                var probeFlags = await openVpnServerOverviewQuery.GetExternalProbeFlagsAsync(serverIds, stoppingToken);

                foreach (var status in statuses)
                {
                    var vpnServerId = status.ServiceStatus.VpnServerId;

                    var (connectedClients, sessions, devices) =
                        await openVpnServerOverviewQuery.GetClientCountersAsync(vpnServerId, stoppingToken);

                    status.ServiceStatus.CountConnectedClients =
                        connectedFromRedis.GetValueOrDefault(vpnServerId, connectedClients);
                    status.ServiceStatus.CountSessions = sessions;
                    status.ServiceStatus.CountDevices = devices;
                    status.ServiceStatus.IsOnline = onlineFlags.GetValueOrDefault(vpnServerId, false);
                    status.ServiceStatus.IsAvailableByExternalProbe =
                        probeFlags.GetValueOrDefault(vpnServerId, true);
                }

                var audience = await scope.ServiceProvider.GetRequiredService<IVpnServerAudienceService>()
                    .GetForNonAdminAsync(stoppingToken);

                // Service servers stay out of the device total for everyone, admins included.
                var countedIds = serverIds.Where(id => !audience.NoClientDataServerIds.Contains(id)).ToArray();
                var totalDevices = countedIds.Length == 0
                    ? 0
                    : await openVpnServerOverviewQuery.GetConnectedDevicesCountAsync(countedIds, stoppingToken);
                var timestamp = DateTimeOffset.UtcNow;

                await hubContext.Clients.Group(OpenVpnStatusHub.AdminGroupName)
                    .SendAsync("StatusUpdated", new StatusStreamPayload
                    {
                        Statuses = statuses,
                        TotalDevices = totalDevices,
                        TimestampUtc = timestamp,
                    }, stoppingToken);

                // Redacts in place, so it goes after the admin payload is sent.
                foreach (var status in statuses.Where(s => audience.HidesClientData(s.ServiceStatus.VpnServerId)))
                {
                    status.ServiceStatus.CountConnectedClients = 0;
                    status.ServiceStatus.CountSessions = 0;
                    status.ServiceStatus.CountDevices = 0;
                }

                await hubContext.Clients.Group(OpenVpnStatusHub.GroupName)
                    .SendAsync("StatusUpdated", new StatusStreamPayload
                    {
                        Statuses = statuses.Where(s => !audience.IsHidden(s.ServiceStatus.VpnServerId)).ToList(),
                        TotalDevices = totalDevices,
                        TimestampUtc = timestamp,
                    }, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // normal
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Status stream publish error");
            }

            await Task.Delay(700, stoppingToken);//todo: move to settings
        }
    }
}
