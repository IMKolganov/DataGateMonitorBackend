using DataGateMonitor.Models;

namespace DataGateMonitor.DataBase.Services.Query.XrayClientAppTable;

public interface IXrayClientAppQueryService
{
    Task<List<XrayClientApp>> GetByPairs(
        IReadOnlyCollection<(int VpnServerId, string CommonName)> pairs,
        DateTimeOffset? until,
        CancellationToken ct);
}
