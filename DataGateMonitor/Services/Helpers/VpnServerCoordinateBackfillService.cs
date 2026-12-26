using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.Models;

namespace DataGateMonitor.Services.Helpers;

/// <summary>
/// Persists missing server map coordinates after the node reports its public IP during polling.
/// Add/Update skip hostname-only ApiUrls (no DNS on the save path), so this closes that gap.
/// </summary>
public interface IVpnServerCoordinateBackfillService
{
    Task TryBackfillAsync(VpnServer server, string? nodePublicIp, CancellationToken cancellationToken);
}

public sealed class VpnServerCoordinateBackfillService(
    IVpnServerCoordinateEnricher enricher,
    ICommandService<VpnServer, int> vpnServerCommandService,
    ILogger<VpnServerCoordinateBackfillService> logger) : IVpnServerCoordinateBackfillService
{
    public async Task TryBackfillAsync(VpnServer server, string? nodePublicIp, CancellationToken cancellationToken)
    {
        if (server.Latitude is not null || server.Longitude is not null)
            return;
        if (string.IsNullOrWhiteSpace(nodePublicIp))
            return;

        try
        {
            // Work on a copy so the polled entity is not mutated unless the DB write succeeds.
            var probe = new VpnServer { ApiUrl = server.ApiUrl };
            await enricher.TryFillMissingAsync(probe, nodePublicIp, cancellationToken).ConfigureAwait(false);
            if (probe.Latitude is not { } lat || probe.Longitude is not { } lon)
                return;

            var id = server.Id;
            // Never overwrite coordinates set manually in the meantime.
            var rows = await vpnServerCommandService.UpdateWhere(
                s => s.Id == id && s.Latitude == null && s.Longitude == null,
                u => u.SetProperty(x => x.Latitude, lat).SetProperty(x => x.Longitude, lon),
                cancellationToken).ConfigureAwait(false);

            if (rows > 0)
            {
                server.Latitude = lat;
                server.Longitude = lon;
                logger.LogInformation("VpnServerId: {Id}. Backfilled coordinates {Lat}, {Lon} from node public IP.",
                    id, lat, lon);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "VpnServerId: {Id}. Coordinate backfill failed; will retry on next poll.", server.Id);
        }
    }
}
