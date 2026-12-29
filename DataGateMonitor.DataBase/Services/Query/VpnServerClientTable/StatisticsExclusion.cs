using Microsoft.EntityFrameworkCore;
using DataGateMonitor.DataBase.UnitOfWork;
using DataGateMonitor.Models;

namespace DataGateMonitor.DataBase.Services.Query.VpnServerClientTable;

/// <summary>Servers left out of all-server statistics (<see cref="VpnServer.IsExcludedFromStatistics"/>).</summary>
internal static class StatisticsExclusion
{
    /// <returns>Empty when one server is asked for by id: its own statistics stay complete.</returns>
    public static List<int> ServerIds(IUnitOfWork uow, int? vpnServerId)
        => vpnServerId.HasValue
            ? []
            : uow.GetQuery<VpnServer>().AsQueryable()
                .AsNoTracking()
                .Where(s => s.IsExcludedFromStatistics)
                .Select(s => s.Id)
                .ToList();
}
