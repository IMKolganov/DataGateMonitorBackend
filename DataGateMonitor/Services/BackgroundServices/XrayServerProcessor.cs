using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.Models;
using DataGateMonitor.Services.BackgroundServices.Interfaces;
using DataGateMonitor.Services.Helpers;
using DataGateMonitor.Services.VpnManagerReleases;
using DataGateMonitor.Services.XrayNode;

namespace DataGateMonitor.Services.BackgroundServices;

/// <summary>
/// Xray node polling: GET active clients from the agent, sync to <see cref="VpnServerClient"/>, update <see cref="VpnServer.IsOnline"/>.
/// </summary>
public sealed class XrayServerProcessor(
    ILogger<XrayServerProcessor> logger,
    IServiceProvider serviceProvider) : IVpnServerWorkProcessor
{
    private const int MaxPollErrorLength = 2000;

    public async Task ProcessServerAsync(VpnServer server, CancellationToken ct)
    {
        logger.LogInformation(
            "XrayServerProcessor: VpnServerId: {Id}. Name: {Name}. Base Url: {Url}",
            server.Id, server.ServerName, server.ApiUrl);

        using var scope = serviceProvider.CreateScope();
        var xrayApi = scope.ServiceProvider.GetRequiredService<IXrayNodeApiClient>();
        var sync = scope.ServiceProvider.GetRequiredService<IXrayVpnClientSyncService>();
        var serverCmd = scope.ServiceProvider.GetRequiredService<ICommandService<VpnServer, int>>();
        var presence = scope.ServiceProvider.GetRequiredService<IVpnServerClientPresenceService>();

        var now = DateTimeOffset.UtcNow;
        var step = "active clients";
        try
        {
            if (string.IsNullOrWhiteSpace(server.ApiUrl))
                throw new InvalidOperationException("ApiUrl is required for Xray server polling.");

            var clientsPayload = await xrayApi.GetActiveClientsAsync(server.ApiUrl.TrimEnd('/'), ct);
            if (clientsPayload is null)
            {
                throw new HttpRequestException(
                    "Xray node did not return a successful clients response (see logs for status).");
            }

            step = "client sync";
            await sync.SyncConnectedClientsAsync(server, clientsPayload.Clients, ct);

            step = "status log";
            var statusLog = scope.ServiceProvider.GetRequiredService<IXrayVpnServerStatusLogService>();
            await statusLog.TryAppendOrUpdateAsync(server, clientsPayload, ct);

            step = "manager version";
            await scope.ServiceProvider.GetRequiredService<IVpnServerManagerVersionPersister>()
                .TryPersistAsync(server, ct);

            step = "mark online";

            var pollNote = TruncatePollMessage(clientsPayload.PollError);
            var markedOnline = await serverCmd.UpdateWhere(
                s => s.Id == server.Id && !s.IsDeleted && !s.IsDisable,
                u => u.SetProperty(x => x.IsOnline, true)
                    .SetProperty(x => x.LastUpdate, now)
                    .SetProperty(x => x.XrayClientsPolledAt, now)
                    .SetProperty(x => x.XrayClientsPollError, pollNote),
                ct);

            // Deleted or disabled while this poll was running: drop the sessions the poll has just written.
            if (markedOnline == 0)
                await presence.MarkAllDisconnectedAsync(server.Id, ct);

            logger.LogInformation(
                "XrayServerProcessor: VpnServerId: {Id}. Name: {Name}. Synced {Count} client session(s).",
                server.Id, server.ServerName, clientsPayload.Clients.Count);
        }
        catch (Exception ex)
        {
            VpnPollStep.Tag(ex, step);
            var err = TruncatePollMessage(ex.Message);
            await serverCmd.UpdateWhere(
                s => s.Id == server.Id,
                u => u.SetProperty(x => x.IsOnline, false)
                    .SetProperty(x => x.LastUpdate, now)
                    .SetProperty(x => x.XrayClientsPolledAt, now)
                    .SetProperty(x => x.XrayClientsPollError, err),
                ct);
            await presence.MarkAllDisconnectedAsync(server.Id, ct);

            if (NodeTransportFailure.TryDescribe(ex, out var transportError))
            {
                logger.LogWarning(
                    "XrayServerProcessor: node unreachable. VpnServerId: {Id}. Name: {Name}. Url: {Url}. {Error}",
                    server.Id, server.ServerName, server.ApiUrl, transportError);
            }
            else
            {
                logger.LogError(ex,
                    "XrayServerProcessor error. VpnServerId: {Id}. Name: {Name}. Url: {Url}",
                    server.Id, server.ServerName, server.ApiUrl);
            }

            throw;
        }
    }

    private static string? TruncatePollMessage(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return null;
        return message.Length <= MaxPollErrorLength
            ? message
            : message[..MaxPollErrorLength];
    }
}
