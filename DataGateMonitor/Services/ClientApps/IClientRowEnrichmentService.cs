using DataGateMonitor.SharedModels.DataGateMonitor.VpnServerClients.Dto;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;

namespace DataGateMonitor.Services.ClientApps;

/// <summary>Adds client app versions and quota plan names to client grid rows.</summary>
public interface IClientRowEnrichmentService
{
    Task EnrichSessionsAsync(IReadOnlyCollection<VpnClientInfoDto> rows, CancellationToken ct);

    Task EnrichOverviewUsersAsync(
        IReadOnlyCollection<OverviewUserDto> rows,
        int? vpnServerId,
        DateTimeOffset until,
        CancellationToken ct);
}
