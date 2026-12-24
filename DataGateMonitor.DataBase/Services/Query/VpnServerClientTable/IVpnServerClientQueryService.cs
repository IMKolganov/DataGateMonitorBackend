using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.Responses;

namespace DataGateMonitor.DataBase.Services.Query.VpnServerClientTable;

public interface IVpnServerClientQueryService
{
    Task<List<VpnServerClient>> GetAll(CancellationToken ct);
    Task<List<VpnServerClient>> GetAllConnectedByVpnServerId(int vpnServerId, CancellationToken ct);
    /// <summary>All currently connected clients across every VPN server.</summary>
    Task<List<VpnServerClient>> GetAllConnected(CancellationToken ct);
    /// <summary>
    /// One aggregated row per (user, server, common name) that had any session activity
    /// (<c>LastUpdate</c>) at or after <paramref name="since"/>. <c>IsConnected</c> is true only when a
    /// session is flagged connected and was refreshed at or after <paramref name="onlineFreshAfter"/>,
    /// so zombie rows that were never closed do not count as online.
    /// </summary>
    Task<List<VpnServerClient>> GetActivitySince(
        DateTimeOffset since, DateTimeOffset onlineFreshAfter, CancellationToken ct);
    /// <summary>Distinct VPN server ids where the given user has at least one connected session.</summary>
    Task<IReadOnlyList<int>> GetConnectedVpnServerIdsForUserAsync(int? userId, string? externalId, CancellationToken ct);
    Task<VpnServerClient?> GetById(int id, CancellationToken ct);
    Task<VpnServerClient?> GetBySessionAndServerId(Guid session, int vpnServerId, CancellationToken ct);
    Task<IPagedResult<VpnServerClient>> GetPage(int page, int pageSize, CancellationToken ct);
}