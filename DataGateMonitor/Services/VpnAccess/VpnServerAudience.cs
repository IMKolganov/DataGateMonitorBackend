using System.Security.Claims;
using DataGateMonitor.DataBase.UnitOfWork;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Api;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.Services.VpnAccess;

/// <summary>What a caller may not see of admin-only and statistics-excluded servers. Admins see everything.</summary>
/// <param name="HiddenServerIds">Servers the caller must not learn about at all.</param>
/// <param name="NoClientDataServerIds">Servers the caller may list, but not read client or traffic data of.</param>
public sealed record VpnServerAudience(HashSet<int> HiddenServerIds, HashSet<int> NoClientDataServerIds)
{
    /// <summary>No server has this id, so a statistics query filtered by it returns nothing.</summary>
    public const int NoServerId = 0;

    public static VpnServerAudience Admin => new([], []);

    public bool IsHidden(int vpnServerId) => HiddenServerIds.Contains(vpnServerId);

    public bool HidesClientData(int vpnServerId)
        => HiddenServerIds.Contains(vpnServerId) || NoClientDataServerIds.Contains(vpnServerId);

    public bool RestrictsAnything => HiddenServerIds.Count > 0 || NoClientDataServerIds.Count > 0;

    /// <summary>Response cache key fragment: callers with different restrictions must not share entries.</summary>
    public string CacheScopeSuffix => RestrictsAnything
        ? $":hide={string.Join(',', HiddenServerIds.Order())}:nodata={string.Join(',', NoClientDataServerIds.Order())}"
        : string.Empty;

    /// <summary>Replaces a server id the caller may not read with <see cref="NoServerId"/>.</summary>
    public int? Scope(int? vpnServerId)
        => vpnServerId is int id && HidesClientData(id) ? NoServerId : vpnServerId;

    /// <summary>Zeroes the client counters and traffic totals the caller may not see.</summary>
    public void Redact(VpnServerWithStatusDto item)
    {
        if (!HidesClientData(item.VpnServerResponses.VpnServer.Id))
            return;

        item.CountConnectedClients = 0;
        item.CountSessions = 0;
        item.TotalBytesIn = 0;
        item.TotalBytesOut = 0;
        if (item.VpnServerStatusLogResponse is { } log)
        {
            log.BytesIn = 0;
            log.BytesOut = 0;
        }
    }
}

public interface IVpnServerAudienceService
{
    Task<VpnServerAudience> GetAsync(ClaimsPrincipal user, CancellationToken ct);

    /// <summary>Restrictions for anyone who is not a dashboard admin.</summary>
    Task<VpnServerAudience> GetForNonAdminAsync(CancellationToken ct);
}

public sealed class VpnServerAudienceService(IUnitOfWork uow) : IVpnServerAudienceService
{
    public Task<VpnServerAudience> GetAsync(ClaimsPrincipal user, CancellationToken ct)
        => HttpUserContext.IsAdmin(user)
            ? Task.FromResult(VpnServerAudience.Admin)
            : GetForNonAdminAsync(ct);

    public async Task<VpnServerAudience> GetForNonAdminAsync(CancellationToken ct)
    {
        var flagged = await uow.GetQuery<VpnServer>().AsQueryable()
            .AsNoTracking()
            .Where(s => s.IsAdminOnly || s.IsExcludedFromStatistics)
            .Select(s => new { s.Id, s.IsAdminOnly, s.IsExcludedFromStatistics })
            .ToListAsync(ct);

        return new VpnServerAudience(
            flagged.Where(s => s.IsAdminOnly).Select(s => s.Id).ToHashSet(),
            flagged.Where(s => s.IsExcludedFromStatistics).Select(s => s.Id).ToHashSet());
    }
}
