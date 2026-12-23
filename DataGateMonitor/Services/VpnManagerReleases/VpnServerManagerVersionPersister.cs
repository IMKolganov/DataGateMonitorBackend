using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.Mapping.VpnServers;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;
using DataGateMonitor.Services.DataGateOpenVpnManager.Interfaces;
using DataGateMonitor.SharedModels.Enums;

namespace DataGateMonitor.Services.VpnManagerReleases;

public interface IVpnServerManagerVersionPersister
{
    /// <summary>
    /// Fetches node <c>/api/info</c> and stores the manager assembly version on <see cref="VpnServer.ManagerVersion"/>.
    /// Failures are logged and swallowed so callers (background poll) are not disrupted.
    /// </summary>
    Task TryPersistAsync(VpnServer server, CancellationToken cancellationToken);
}

public sealed class VpnServerManagerVersionPersister(
    IMicroserviceInfoService microserviceInfoService,
    ICommandService<VpnServer, int> vpnServerCommandService,
    ILogger<VpnServerManagerVersionPersister> logger) : IVpnServerManagerVersionPersister
{
    private const int MaxVersionLength = 64;

    public async Task TryPersistAsync(VpnServer server, CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(server.ApiUrl))
                return;

            var info = await microserviceInfoService.GetInfoAsync(server.Id, cancellationToken);
            await PersistVersionAsync(server, info, cancellationToken);
            await PersistXrayNodeConfigAsync(server, info, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex,
                "Could not persist manager version for VpnServerId={VpnServerId} ({Name})",
                server.Id, server.ServerName);
        }
    }

    private async Task PersistVersionAsync(VpnServer server, VpnMicroserviceDiagnosticsDto info,
        CancellationToken cancellationToken)
    {
        var version = info.ServerType == VpnServerType.Xray
            ? info.Xray?.Version
            : info.OpenVpn?.Version;

        if (string.IsNullOrWhiteSpace(version))
            return;

        var trimmed = version.Trim();
        if (trimmed.Length > MaxVersionLength)
            trimmed = trimmed[..MaxVersionLength];

        if (string.Equals(server.ManagerVersion, trimmed, StringComparison.Ordinal))
            return;

        var now = DateTimeOffset.UtcNow;
        await vpnServerCommandService.UpdateWhere(
            s => s.Id == server.Id,
            u => u.SetProperty(x => x.ManagerVersion, trimmed)
                .SetProperty(x => x.LastUpdate, now),
            cancellationToken);

        server.ManagerVersion = trimmed;
        server.LastUpdate = now;
    }

    /// <summary>
    /// Stores the node-reported Xray runtime config (no secrets). Written only when it changed, so the
    /// frequent poll does not turn into a write per cycle; <see cref="VpnServer.XrayNodeConfigUpdatedAt"/> is
    /// therefore the time the reported configuration last changed. Nodes that do not report it leave the
    /// previous snapshot untouched.
    /// </summary>
    private async Task PersistXrayNodeConfigAsync(VpnServer server, VpnMicroserviceDiagnosticsDto info,
        CancellationToken cancellationToken)
    {
        var node = info.ServerType == VpnServerType.Xray ? info.Xray?.Config?.Node : null;
        if (node is null)
            return;

        var json = XrayNodeConfigJson.Serialize(node);
        // jsonb does not keep key order, so compare normalized forms rather than raw strings.
        var stored = XrayNodeConfigJson.Deserialize(server.XrayNodeConfigJson);
        if (stored is not null && string.Equals(XrayNodeConfigJson.Serialize(stored), json, StringComparison.Ordinal))
            return;

        var now = DateTimeOffset.UtcNow;
        await vpnServerCommandService.UpdateWhere(
            s => s.Id == server.Id,
            u => u.SetProperty(x => x.XrayNodeConfigJson, json)
                .SetProperty(x => x.XrayNodeConfigUpdatedAt, now),
            cancellationToken);

        server.XrayNodeConfigJson = json;
        server.XrayNodeConfigUpdatedAt = now;
    }
}
