using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Cache;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.Services.Helpers;

public interface IVpnServerClientPresenceService
{
    /// <summary>
    /// Marks all connected sessions for a VPN server as disconnected and zeroes the Redis counter.
    /// Use when the node is unreachable, disabled, deleted, or otherwise no longer observed.
    /// </summary>
    Task MarkAllDisconnectedAsync(int vpnServerId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes offline every soft-deleted server that still looks online or has connected sessions.
    /// Deleted servers are never polled again, so nothing else would clear them.
    /// </summary>
    Task ClearDeletedServersAsync(CancellationToken cancellationToken);
}

public sealed class VpnServerClientPresenceService(
    ICommandService<VpnServerClient, int> vpnServerClientCommandService,
    ICommandService<VpnServer, int> vpnServerCommandService,
    IQueryService<VpnServer, int> vpnServerQueryService,
    IQueryService<VpnServerClient, int> vpnServerClientQueryService,
    IConnectedClientsCounterStore connectedClientsCounterStore,
    ILogger<VpnServerClientPresenceService> logger) : IVpnServerClientPresenceService
{
    public async Task MarkAllDisconnectedAsync(int vpnServerId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var updated = await vpnServerClientCommandService.UpdateWhere(
            x => x.VpnServerId == vpnServerId && x.IsConnected,
            s => s
                .SetProperty(c => c.IsConnected, false)
                .SetProperty(c => c.DisconnectedAt, now)
                .SetProperty(c => c.LastUpdate, now),
            cancellationToken);

        await connectedClientsCounterStore.SetAsync(vpnServerId, 0, cancellationToken);

        logger.LogInformation(
            "VpnServerId: {Id}. Marked {Count} connected client session(s) disconnected; Redis counter set to 0.",
            vpnServerId, updated);
    }

    public async Task ClearDeletedServersAsync(CancellationToken cancellationToken)
    {
        var clients = vpnServerClientQueryService.Query();
        var staleIds = await vpnServerQueryService.Query()
            .Where(s => s.IsDeleted
                        && (s.IsOnline || clients.Any(c => c.VpnServerId == s.Id && c.IsConnected)))
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);

        foreach (var id in staleIds)
        {
            var now = DateTimeOffset.UtcNow;
            await vpnServerCommandService.UpdateWhere(
                s => s.Id == id,
                u => u.SetProperty(x => x.IsOnline, false)
                    .SetProperty(x => x.LastUpdate, now),
                cancellationToken);
            await MarkAllDisconnectedAsync(id, cancellationToken);
        }
    }
}
