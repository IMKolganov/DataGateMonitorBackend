using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServerEvent.Dto;
using DataGateMonitor.SharedModels.Responses;

namespace DataGateMonitor.DataBase.Services.Query.VpnServerEventLogTable;

public interface IVpnServerEventLogQueryService
{
    Task<List<VpnServerEventLog>> GetAll(CancellationToken ct);
    Task<VpnServerEventLog?> GetById(int id, CancellationToken ct);

    Task<IPagedResult<VpnServerEventLog>> GetByVpnServerId(
        int vpnServerId,
        int page,
        int pageSize,
        CancellationToken ct,
        IReadOnlyList<string>? commonNames = null,
        string? eventType = null);

    Task<IReadOnlyList<VpnClientAppVersionSummaryItemDto>> GetAppVersionSummaryAsync(
        int vpnServerId,
        IReadOnlyList<string>? commonNames,
        CancellationToken ct);

    /// <summary>Latest connect event carrying a client version, one per server/common-name pair.</summary>
    Task<List<VpnServerEventLog>> GetLatestClientVersionEventsAsync(
        IReadOnlyCollection<(int VpnServerId, string CommonName)> pairs,
        DateTimeOffset? until,
        CancellationToken ct);

    /// <summary>Distinct <c>IV_VER</c> / <c>IV_GUI_VER</c> combinations on connect events since the given time.</summary>
    Task<List<(string? IvVer, string? IvGuiVer)>> GetClientVersionStringsSinceAsync(
        DateTimeOffset since,
        CancellationToken ct);

    Task<IPagedResult<VpnServerEventLog>> GetPage(int page, int pageSize, CancellationToken ct);
}