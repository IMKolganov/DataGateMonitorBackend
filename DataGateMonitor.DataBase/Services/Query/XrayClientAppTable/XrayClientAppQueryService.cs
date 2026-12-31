using DataGateMonitor.Models;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.DataBase.Services.Query.XrayClientAppTable;

public class XrayClientAppQueryService(IQueryService<XrayClientApp, int> q) : IXrayClientAppQueryService
{
    public async Task<List<XrayClientApp>> GetByPairs(
        IReadOnlyCollection<(int VpnServerId, string CommonName)> pairs,
        DateTimeOffset? until,
        CancellationToken ct)
    {
        if (pairs.Count == 0)
            return [];

        var serverIds = pairs.Select(p => p.VpnServerId).Distinct().ToList();
        var commonNames = pairs.Select(p => p.CommonName).Distinct(StringComparer.Ordinal).ToList();

        var query = q.Query()
            .Where(x => serverIds.Contains(x.VpnServerId) && commonNames.Contains(x.CommonName));
        if (until is { } to)
        {
            var toUtc = to.ToUniversalTime();
            query = query.Where(x => x.LastUpdate <= toUtc);
        }

        var rows = await query.AsNoTracking().ToListAsync(ct);

        // The two IN filters also match mixed server/name combinations that were not asked for.
        var wanted = pairs.ToHashSet();
        return rows.Where(x => wanted.Contains((x.VpnServerId, x.CommonName))).ToList();
    }
}
