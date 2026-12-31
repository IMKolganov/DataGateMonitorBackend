using Microsoft.Extensions.Caching.Memory;
using DataGateMonitor.DataBase.Services.Query.IssuedOvpnFileTable;
using DataGateMonitor.DataBase.Services.Query.QuotaPlanTable;
using DataGateMonitor.DataBase.Services.Query.UserQuotaPlanTable;
using DataGateMonitor.DataBase.Services.Query.UserTable;
using DataGateMonitor.DataBase.Services.Query.VpnServerEventLogTable;
using DataGateMonitor.DataBase.Services.Query.IssuedXrayClientLinkTable;
using DataGateMonitor.DataBase.Services.Query.XrayClientAppTable;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServerClients.Dto;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;

namespace DataGateMonitor.Services.ClientApps;

public class ClientRowEnrichmentService(
    IVpnServerEventLogQueryService eventLogs,
    IIssuedOvpnFileQueryService issuedFiles,
    IUserQueryService users,
    IUserQuotaPlanQueryService userQuotaPlans,
    IQuotaPlanQueryService quotaPlans,
    IMemoryCache cache,
    IXrayClientAppQueryService xrayApps,
    IIssuedXrayClientLinkQueryService xrayLinks) : IClientRowEnrichmentService
{
    private const string LatestVersionsCacheKey = "client-apps:latest-datagate-versions";
    private static readonly TimeSpan LatestVersionsCacheTtl = TimeSpan.FromHours(1);
    private static readonly TimeSpan LatestVersionsWindow = TimeSpan.FromDays(30);

    public async Task EnrichSessionsAsync(IReadOnlyCollection<VpnClientInfoDto> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
            return;

        var pairs = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.CommonName))
            .Select(r => (r.VpnServerId, r.CommonName))
            .Distinct()
            .ToList();
        var events = (await eventLogs.GetLatestClientVersionEventsAsync(pairs, null, ct))
            .ToDictionary(e => (e.VpnServerId, e.CommonName!));
        var seen = (await xrayApps.GetByPairs(pairs.Where(p => !events.ContainsKey(p)).ToList(), null, ct))
            .ToDictionary(a => (a.VpnServerId, a.CommonName));
        var latest = events.Count == 0 && seen.Count == 0 ? null : await GetLatestVersionsAsync(ct);
        var plans = await GetPlanNamesAsync(rows.Select(r => r.ExternalId), ct);

        foreach (var row in rows)
        {
            if (events.TryGetValue((row.VpnServerId, row.CommonName), out var e))
                row.ClientApps = [ToDto(e, latest!)];
            else if (seen.TryGetValue((row.VpnServerId, row.CommonName), out var app)
                     && XrayClientAppLabel.For(app) is { } label)
                row.ClientApps = [ToDto(label, app.LastUpdate, latest!)];
            else if (XrayClientAppLabel.PlatformFromCommonName(row.CommonName ?? string.Empty) is { } platform)
                row.ClientApps = [new ClientAppInfoDto { Raw = platform, LastConnectedAtUtc = row.ConnectedSince }];
            row.QuotaPlanName = plans.GetValueOrDefault(row.ExternalId ?? string.Empty);
        }
    }

    public async Task EnrichOverviewUsersAsync(
        IReadOnlyCollection<OverviewUserDto> rows,
        int? vpnServerId,
        DateTimeOffset until,
        CancellationToken ct)
    {
        var externalIds = rows
            .Select(r => r.ExternalId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (externalIds.Count == 0)
            return;

        var files = await issuedFiles.GetAllByExternalIds(externalIds, ct);
        var links = await xrayLinks.GetAllByExternalIds(externalIds, ct);
        var pairsByUser = files
            .SelectMany(kv => kv.Value.Select(f => (ExternalId: kv.Key, f.VpnServerId, f.CommonName)))
            .Concat(links.Select(l => (l.ExternalId, l.VpnServerId, l.CommonName)))
            .Where(f => vpnServerId is null || f.VpnServerId == vpnServerId)
            .GroupBy(f => f.ExternalId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(f => (f.VpnServerId, f.CommonName)).Distinct().ToList(),
                StringComparer.Ordinal);

        var events = (await eventLogs.GetLatestClientVersionEventsAsync(
                pairsByUser.Values.SelectMany(p => p).Distinct().ToList(), until, ct))
            .ToDictionary(e => (e.VpnServerId, e.CommonName!));
        var seen = (await xrayApps.GetByPairs(
                pairsByUser.Values.SelectMany(p => p).Distinct().ToList(), until, ct))
            .ToDictionary(a => (a.VpnServerId, a.CommonName));
        var latest = events.Count == 0 && seen.Count == 0 ? null : await GetLatestVersionsAsync(ct);
        var plans = await GetPlanNamesAsync(externalIds, ct);

        foreach (var row in rows)
        {
            var externalId = row.ExternalId ?? string.Empty;
            row.QuotaPlanName = plans.GetValueOrDefault(externalId);
            if (!pairsByUser.TryGetValue(externalId, out var pairs))
                continue;

            // One entry per app (phone, desktop, ...), the most recently used one.
            var fromEvents = pairs
                .Where(events.ContainsKey)
                .Select(p => events[p])
                .Select(e => (
                    Platform: DataGateClientVersion.FromPeerInfo(e.IvVer, e.IvGuiVer)?.Platform ?? string.Empty,
                    App: ToDto(e, latest!)));
            var fromXray = pairs
                .Where(seen.ContainsKey)
                .Select(p => seen[p])
                .Select(a => (App: a, Label: XrayClientAppLabel.For(a)))
                .Where(x => x.Label is not null)
                .Select(x => (
                    // An old build has no version to parse, so its name is its platform.
                    Platform: x.App.ClientName ?? x.Label!,
                    App: ToDto(x.Label!, x.App.LastUpdate, latest!)));

            row.ClientApps = fromEvents.Concat(fromXray)
                .GroupBy(x => x.Platform)
                .Select(g => g.MaxBy(x => x.App.LastConnectedAtUtc).App)
                .OrderByDescending(a => a.LastConnectedAtUtc)
                .ToList();
        }
    }

    private static ClientAppInfoDto ToDto(VpnServerEventLog e, IReadOnlyDictionary<string, Version> latest)
    {
        var raw = DataGateClientVersion.FromPeerInfo(e.IvVer, e.IvGuiVer)?.Raw
                  ?? (string.IsNullOrWhiteSpace(e.IvGuiVer) ? e.IvVer! : e.IvGuiVer);
        return ToDto(raw, e.EventTimeUtc ?? e.CreateDate, latest);
    }

    private static ClientAppInfoDto ToDto(string raw, DateTimeOffset at, IReadOnlyDictionary<string, Version> latest)
    {
        var app = DataGateClientVersion.Parse(raw);
        var newest = app is null ? null : latest.GetValueOrDefault(app.Platform);

        return new ClientAppInfoDto
        {
            Raw = raw,
            IsOutdated = newest is not null && app!.IsFarBehind(newest),
            LatestVersion = newest?.ToString(),
            LastConnectedAtUtc = at,
        };
    }

    private async Task<IReadOnlyDictionary<string, Version>> GetLatestVersionsAsync(CancellationToken ct)
    {
        if (cache.TryGetValue(LatestVersionsCacheKey, out IReadOnlyDictionary<string, Version>? cached))
            return cached!;

        var strings = await eventLogs.GetClientVersionStringsSinceAsync(
            DateTimeOffset.UtcNow - LatestVersionsWindow, ct);
        IReadOnlyDictionary<string, Version> latest = strings
            .Select(s => DataGateClientVersion.FromPeerInfo(s.IvVer, s.IvGuiVer))
            .OfType<DataGateClientVersion>()
            .GroupBy(a => a.Platform)
            .ToDictionary(g => g.Key, g => g.Max(a => a.Version)!);

        cache.Set(LatestVersionsCacheKey, latest, LatestVersionsCacheTtl);
        return latest;
    }

    private async Task<IReadOnlyDictionary<string, string>> GetPlanNamesAsync(
        IEnumerable<string?> externalIds,
        CancellationToken ct)
    {
        var ids = externalIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ids.Count == 0)
            return result;

        var usersByExternalId = await users.GetByExternalIds(ids, ct);
        var planIdByUser = (await userQuotaPlans.GetAllActive(ct))
            .ToDictionary(a => a.UserId, a => a.QuotaPlanId);
        var planNames = (await quotaPlans.GetAll(ct)).ToDictionary(p => p.Id, p => p.Name);

        foreach (var (externalId, user) in usersByExternalId)
        {
            if (planIdByUser.TryGetValue(user.Id, out var planId) && planNames.TryGetValue(planId, out var name))
                result[externalId] = name;
        }

        return result;
    }
}
