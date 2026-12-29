using DataGateMonitor.Configurations;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using W = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire;

namespace DataGateMonitor.Services.ClientDiagnostics;

public interface IClientDiagnosticsAnalyticsService
{
    Task<ClientDiagnosticSummaryDto> GetSummaryAsync(ClientDiagnosticQuery filter, CancellationToken ct);
    Task<ClientDiagnosticReportListDto> GetReportsAsync(ClientDiagnosticQuery filter, CancellationToken ct);
    Task<ClientDiagnosticReportDto?> GetReportAsync(long reportId, CancellationToken ct);
    Task<ClientDiagnosticSessionDto?> GetSessionAsync(Guid connectionSessionId, CancellationToken ct);
    Task<ClientDiagnosticServerListDto> GetServersAsync(ClientDiagnosticQuery filter, CancellationToken ct);
    Task<ClientDiagnosticServerStatsDto?> GetServerAsync(int serverId, ClientDiagnosticQuery filter, CancellationToken ct);
    Task<ClientDiagnosticFailureStatsDto> GetFailuresAsync(ClientDiagnosticQuery filter, CancellationToken ct);
    Task<ClientDiagnosticFailoverStatsDto> GetFailoverAsync(ClientDiagnosticQuery filter, CancellationToken ct);
    Task<ClientDiagnosticVersionListDto> GetVersionsAsync(ClientDiagnosticQuery filter, CancellationToken ct);
    Task<ClientDiagnosticNetworkAvailabilityDto> GetNetworkAvailabilityAsync(ClientDiagnosticQuery filter, CancellationToken ct);
    Task<ClientDiagnosticTimeSeriesDto> GetTimeSeriesAsync(ClientDiagnosticQuery filter, CancellationToken ct);
}

/// <summary>
/// Server-side aggregation over the diagnostics tables (AsNoTracking, bounded ranges, no table loaded into memory).
///
/// Session outcome (one per ConnectionSessionId, priority order):
///   Established     - any ConnectionEstablished/TunnelEstablished event
///   PolicyRejected  - else any AuthenticationFailed/SubscriptionRequired/QuotaExceeded/AccessRevoked/PermissionDenied event
///   Failed          - else any terminal infrastructure failure event (ConnectionFailed, AllServersFailed, NoEligibleServers, ...)
///   Cancelled       - else UserCancelled/UserDisconnected/ApplicationStopped
///   Incomplete      - otherwise (no terminal outcome received yet, e.g. report still in an offline queue)
/// Flags are order-independent (existence per session), so duplicates, retries and out-of-order delivery cannot double count.
/// Connection success rate = Established / (Established + Failed). Cancelled, PolicyRejected and Incomplete sessions are never in the denominator,
/// and reports without a ConnectionSessionId never contribute to session metrics.
/// </summary>
public sealed class ClientDiagnosticsAnalyticsService(
    ApplicationDbContext db,
    IClientDiagnosticsSettings settings,
    TimeProvider timeProvider) : IClientDiagnosticsAnalyticsService
{
    private static readonly string[] Established = W.EventTypes.Established.ToArray();
    private static readonly string[] Policy = W.EventTypes.PolicyRejection.ToArray();
    private static readonly string[] InfraFail = W.EventTypes.InfrastructureFailure.ToArray();
    private static readonly string[] Ended = W.EventTypes.ExpectedEnd.ToArray();
    private static readonly string[] UnexpectedDisc = W.EventTypes.UnexpectedDisconnect.ToArray();
    private static readonly string[] NonInfraReasons = W.FailureReasons.NonInfrastructure.ToArray();
    private static readonly string[] ReconnectEvents = [W.EventTypes.ReconnectSucceeded, W.EventTypes.ReconnectFailed];
    private static readonly string[] FailoverEvents = [W.EventTypes.FailoverSucceeded, W.EventTypes.FailoverFailed];
    private static readonly string[] RecoveryEvents = [W.EventTypes.ReconnectSucceeded, W.EventTypes.FailoverSucceeded];
    private static readonly string[] AttemptFailureEvents =
        [W.EventTypes.ConnectionAttemptFailed, W.EventTypes.ReconnectFailed, W.EventTypes.FailoverFailed, W.EventTypes.FailoverSucceeded];
    private static readonly string[] DurationEvents =
        [W.EventTypes.ConnectionLost, W.EventTypes.TunnelUnresponsive, W.EventTypes.UserDisconnected, W.EventTypes.ApplicationStopped];

    private static readonly JsonSerializerSettings Json = new() { NullValueHandling = NullValueHandling.Ignore };

    // ---------------- range / filter ----------------

    private (DateTimeOffset From, DateTimeOffset To) ResolveRange(ClientDiagnosticQuery f)
    {
        var o = settings.Current;
        var to = (f.ToUtc ?? timeProvider.GetUtcNow()).ToUniversalTime();
        var from = (f.FromUtc ?? to.AddDays(-7)).ToUniversalTime();
        if (from >= to)
            throw new ClientDiagnosticsRangeException("fromUtc must be before toUtc.");
        if (to - from > TimeSpan.FromDays(o.AdminMaxRangeDays))
            throw new ClientDiagnosticsRangeException($"The requested range exceeds {o.AdminMaxRangeDays} days.");
        return (from, to);
    }

    private IQueryable<ClientDiagnosticReport> Filtered(ClientDiagnosticQuery f, DateTimeOffset from, DateTimeOffset to,
        bool ignoreServer = false)
    {
        var q = db.ClientDiagnosticReports.AsNoTracking().Where(r => r.OccurredAtUtc >= from && r.OccurredAtUtc < to);
        if (!string.IsNullOrWhiteSpace(f.Platform))
        {
            // Stored platforms are canonical ("macOS"); accept any casing from the admin UI.
            var v = f.Platform.Trim();
            v = W.Platforms.All.FirstOrDefault(k => string.Equals(k, v, StringComparison.OrdinalIgnoreCase)) ?? v;
            q = q.Where(r => r.Platform == v);
        }
        if (!string.IsNullOrWhiteSpace(f.ClientVersion)) { var v = f.ClientVersion.Trim(); q = q.Where(r => r.ClientVersion == v); }
        if (!string.IsNullOrWhiteSpace(f.OsVersion)) { var v = f.OsVersion.Trim(); q = q.Where(r => r.OsVersion == v); }
        if (f.ServerId is int sid && !ignoreServer) q = q.Where(r => r.ServerId == sid);
        if (!string.IsNullOrWhiteSpace(f.Protocol)) { var v = f.Protocol.Trim(); q = q.Where(r => r.Protocol == v); }
        if (!string.IsNullOrWhiteSpace(f.Transport)) { var v = f.Transport.Trim(); q = q.Where(r => r.Transport == v); }
        if (!string.IsNullOrWhiteSpace(f.NetworkType)) { var v = f.NetworkType.Trim(); q = q.Where(r => r.NetworkType == v); }
        if (!string.IsNullOrWhiteSpace(f.Country)) { var v = f.Country.Trim().ToUpperInvariant(); q = q.Where(r => r.CountryCode == v); }
        if (f.Asn is int asn) q = q.Where(r => r.Asn == asn);
        if (!string.IsNullOrWhiteSpace(f.EventType)) { var v = f.EventType.Trim(); q = q.Where(r => r.EventType == v); }
        if (!string.IsNullOrWhiteSpace(f.FailureReason)) { var v = f.FailureReason.Trim(); q = q.Where(r => r.FailureReason == v); }
        if (!string.IsNullOrWhiteSpace(f.Severity)) { var v = f.Severity.Trim(); q = q.Where(r => r.Severity == v); }
        if (f.Recovered is bool rec) q = q.Where(r => r.Recovered == rec);
        return q;
    }

    // ---------------- sessions ----------------

    private sealed record SessionCounts(long Sessions, long Established, long Failed, long PolicyRejected, long Cancelled, long Incomplete,
        long WithPolicyEvent, long Recovered, long EstablishedAfterFailure);

    /// <summary>
    /// Session metrics. A session is judged on ALL of its reports (so an outcome that arrived outside the requested range, or in a
    /// later out-of-order delivery, is not lost) and belongs to the range in which its FIRST report occurred: consecutive ranges
    /// therefore partition sessions without double counting. Filters (platform, server, ...) select which sessions are candidates.
    /// </summary>
    private async Task<SessionCounts> CountSessionsAsync(IQueryable<ClientDiagnosticReport> q, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var candidates = q.Where(r => r.ConnectionSessionId != null).Select(r => r.ConnectionSessionId).Distinct();
        var perSession = db.ClientDiagnosticReports.AsNoTracking()
            .Where(r => candidates.Contains(r.ConnectionSessionId))
            .GroupBy(r => r.ConnectionSessionId)
            .Select(g => new
            {
                First = g.Min(r => r.OccurredAtUtc),
                Est = g.Max(r => Established.Contains(r.EventType) ? 1 : 0),
                Pol = g.Max(r => Policy.Contains(r.EventType) ? 1 : 0),
                Fail = g.Max(r => InfraFail.Contains(r.EventType) ? 1 : 0),
                End = g.Max(r => Ended.Contains(r.EventType) ? 1 : 0),
                Rec = g.Max(r => RecoveryEvents.Contains(r.EventType) ? 1 : 0),
                Af = g.Max(r => AttemptFailureEvents.Contains(r.EventType) ? 1 : 0)
            })
            .Where(s => s.First >= from && s.First < to);

        var rows = await perSession
            .GroupBy(s => new { s.Est, s.Pol, s.Fail, s.End, s.Rec, s.Af })
            .Select(g => new { g.Key.Est, g.Key.Pol, g.Key.Fail, g.Key.End, g.Key.Rec, g.Key.Af, N = g.Count() })
            .ToListAsync(ct);

        long total = 0, est = 0, fail = 0, pol = 0, can = 0, inc = 0, polAny = 0, rec = 0, estAfterFail = 0;
        foreach (var r in rows)
        {
            total += r.N;
            if (r.Pol == 1) polAny += r.N;
            if (r.Rec == 1) rec += r.N;
            if (r.Est == 1)
            {
                est += r.N;
                if (r.Af == 1) estAfterFail += r.N;
            }
            else if (r.Pol == 1) pol += r.N;
            else if (r.Fail == 1) fail += r.N;
            else if (r.End == 1) can += r.N;
            else inc += r.N;
        }
        return new SessionCounts(total, est, fail, pol, can, inc, polAny, rec, estAfterFail);
    }

    /// <summary>Distinct sessions; reports without a session count one each (they cannot be grouped).</summary>
    private static async Task<long> CountSessionsOrReportsAsync(IQueryable<ClientDiagnosticReport> q, CancellationToken ct)
    {
        var withSession = await q.Where(r => r.ConnectionSessionId != null).Select(r => r.ConnectionSessionId).Distinct().CountAsync(ct);
        var without = await q.CountAsync(r => r.ConnectionSessionId == null, ct);
        return withSession + without;
    }

    private static ClientDiagnosticRatioDto Ratio(long num, long den, string definition) =>
        new() { Numerator = num, Denominator = den, Rate = den == 0 ? null : (double)num / den, Definition = definition };

    /// <summary>Portable percentile over a bounded, server-side ordered column (no rows loaded except the one needed).</summary>
    private static async Task<double?> PercentileAsync(IQueryable<long> values, double p, CancellationToken ct)
    {
        var count = await values.CountAsync(ct);
        if (count == 0) return null;
        var idx = (int)Math.Ceiling(p * count) - 1;
        idx = Math.Clamp(idx, 0, count - 1);
        return await values.OrderBy(v => v).Skip(idx).Take(1).Select(v => (double)v).FirstAsync(ct);
    }

    // ---------------- summary ----------------

    public async Task<ClientDiagnosticSummaryDto> GetSummaryAsync(ClientDiagnosticQuery f, CancellationToken ct)
    {
        var (from, to) = ResolveRange(f);
        var q = Filtered(f, from, to);

        var summary = new ClientDiagnosticSummaryDto { FromUtc = from, ToUtc = to };
        summary.TotalReports = await q.CountAsync(ct);
        summary.DistinctInstallations = await q.Where(r => r.InstallationId != null).Select(r => r.InstallationId).Distinct().CountAsync(ct);
        summary.ReportsWithoutSession = await q.CountAsync(r => r.ConnectionSessionId == null, ct);

        var sessions = await CountSessionsAsync(q, from, to, ct);
        summary.LogicalSessions = sessions.Sessions;
        summary.EstablishedSessions = sessions.Established;
        summary.FailedSessions = sessions.Failed;
        summary.PolicyRejectedSessions = sessions.PolicyRejected;
        summary.CancelledSessions = sessions.Cancelled;
        summary.IncompleteSessions = sessions.Incomplete;
        summary.ConnectionSuccessRate = Ratio(sessions.Established, sessions.Established + sessions.Failed,
            "Sessions that reached a tunnel / (sessions that reached a tunnel + sessions that ended in an infrastructure failure). Cancelled, policy-rejected and incomplete sessions are excluded.");

        var attempts = q.SelectMany(r => r.Attempts);
        var attemptsOk = await attempts.CountAsync(a => a.Result == W.AttemptResults.Succeeded, ct);
        var attemptsFail = await attempts.CountAsync(a => a.Result == W.AttemptResults.Failed, ct);
        summary.DistinctAttempts = await attempts.CountAsync(ct);
        summary.AttemptSuccessRate = Ratio(attemptsOk, attemptsOk + attemptsFail,
            "Attempts with result Succeeded / attempts with result Succeeded or Failed. Each attemptId is stored once; Cancelled and Skipped attempts are excluded.");
        summary.AvgConnectionEstablishmentMs = await attempts
            .Where(a => a.Result == W.AttemptResults.Succeeded && a.DurationMs != null)
            .Select(a => (double?)a.DurationMs).AverageAsync(ct);

        summary.UnexpectedDisconnections = await CountSessionsOrReportsAsync(
            q.Where(r => UnexpectedDisc.Contains(r.EventType) && r.UserInitiated != true), ct);
        summary.UnexpectedDisconnectEvents = await q.CountAsync(r => UnexpectedDisc.Contains(r.EventType) && r.UserInitiated != true, ct);
        summary.ReconnectEvents = await q.CountAsync(r => ReconnectEvents.Contains(r.EventType), ct);
        summary.SessionsRecovered = sessions.Recovered;
        summary.SessionsWithPolicyEvent = sessions.WithPolicyEvent;
        summary.SessionsEstablishedAfterFailure = sessions.EstablishedAfterFailure;
        summary.UserInitiatedDisconnections = await CountSessionsOrReportsAsync(
            q.Where(r => r.EventType == W.EventTypes.UserDisconnected || (r.UserInitiated == true && r.EventType != W.EventTypes.UserCancelled)), ct);
        summary.AllServersFailedCount = await CountSessionsOrReportsAsync(q.Where(r => r.EventType == W.EventTypes.AllServersFailed), ct);
        summary.RecoveryBudgetExhaustedCount = await CountSessionsOrReportsAsync(q.Where(r => r.EventType == W.EventTypes.RecoveryBudgetExhausted), ct);

        summary.ReconnectSuccessRate = await RecoveryRatioAsync(q, W.EventTypes.ReconnectSucceeded, W.EventTypes.ReconnectFailed,
            "Sessions with a ReconnectSucceeded / sessions with a ReconnectSucceeded or ReconnectFailed.", ct);
        summary.FailoverSuccessRate = await RecoveryRatioAsync(q, W.EventTypes.FailoverSucceeded, W.EventTypes.FailoverFailed,
            "Sessions with a FailoverSucceeded / sessions with a FailoverSucceeded or FailoverFailed.", ct);

        summary.AvgRecoveryDurationMs = await q.Where(r => r.RecoveryDurationMs != null && r.Recovered == true)
            .Select(r => (double?)r.RecoveryDurationMs).AverageAsync(ct);

        var durations = q.Where(r => r.ConnectedDurationMs != null && DurationEvents.Contains(r.EventType))
            .Select(r => r.ConnectedDurationMs!.Value);
        summary.ConnectedDurationP50Ms = await PercentileAsync(durations, 0.50, ct);
        summary.ConnectedDurationP95Ms = await PercentileAsync(durations, 0.95, ct);
        summary.ConnectedDurationP99Ms = await PercentileAsync(durations, 0.99, ct);

        var infraFailures = q.Where(r => r.FailureReason != null && !NonInfraReasons.Contains(r.FailureReason)
                                         && r.EventType != W.EventTypes.UserCancelled);
        summary.TopFailureStages = await TopAsync(infraFailures.Where(r => r.FailureStage != null).GroupBy(r => r.FailureStage!)
            .Select(g => new ClientDiagnosticCountDto { Key = g.Key, Count = g.Count() }), 10, ct);
        summary.TopFailureReasons = await TopAsync(infraFailures.GroupBy(r => r.FailureReason!)
            .Select(g => new ClientDiagnosticCountDto { Key = g.Key, Count = g.Count() }), 10, ct);

        var rate = settings.Current.Policy.SuccessfulSessionSampleRate;
        summary.Coverage = new ClientDiagnosticCoverageDto
        {
            SuccessfulSessionSampleRate = rate,
            SuccessRateMayBeBiased = rate < 1.0,
            SampleSize = sessions.Sessions,
            Note = rate < 1.0
                ? "Successful sessions are sampled by clients, so success counts are under-reported and success rates are biased low. Failure counts are complete for instrumented clients."
                : "All instrumented clients report every session. Legacy clients that send no diagnostics are not in any denominator."
        };
        return summary;
    }

    private async Task<ClientDiagnosticRatioDto> RecoveryRatioAsync(IQueryable<ClientDiagnosticReport> q, string ok, string bad,
        string definition, CancellationToken ct)
    {
        var okSessions = await q.Where(r => r.EventType == ok && r.ConnectionSessionId != null).Select(r => r.ConnectionSessionId).Distinct().CountAsync(ct);
        var anySessions = await q.Where(r => (r.EventType == ok || r.EventType == bad) && r.ConnectionSessionId != null)
            .Select(r => r.ConnectionSessionId).Distinct().CountAsync(ct);
        return Ratio(okSessions, anySessions, definition);
    }

    private static Task<List<ClientDiagnosticCountDto>> TopAsync(IQueryable<ClientDiagnosticCountDto> grouped, int n, CancellationToken ct) =>
        grouped.OrderByDescending(x => x.Count).ThenBy(x => x.Key).Take(n).ToListAsync(ct);

    // ---------------- reports / sessions ----------------

    public async Task<ClientDiagnosticReportListDto> GetReportsAsync(ClientDiagnosticQuery f, CancellationToken ct)
    {
        var (from, to) = ResolveRange(f);
        var o = settings.Current;
        var pageSize = Math.Clamp(f.PageSize, 1, o.AdminMaxPageSize);
        var page = Math.Max(1, f.Page);
        var q = Filtered(f, from, to);
        var total = await q.LongCountAsync(ct);
        var rows = await q.OrderByDescending(r => r.OccurredAtUtc).ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new ClientDiagnosticReportListDto
        {
            Page = page, PageSize = pageSize, Total = total,
            Items = rows.Select(r => ToDto(r, includeDetails: false)).ToList()
        };
    }

    public async Task<ClientDiagnosticReportDto?> GetReportAsync(long reportId, CancellationToken ct)
    {
        var r = await db.ClientDiagnosticReports.AsNoTracking().Include(x => x.Attempts).FirstOrDefaultAsync(x => x.Id == reportId, ct);
        return r is null ? null : ToDto(r, includeDetails: true);
    }

    public async Task<ClientDiagnosticSessionDto?> GetSessionAsync(Guid connectionSessionId, CancellationToken ct)
    {
        var rows = await db.ClientDiagnosticReports.AsNoTracking().Include(r => r.Attempts)
            .Where(r => r.ConnectionSessionId == connectionSessionId)
            .OrderBy(r => r.SequenceNumber).ThenBy(r => r.OccurredAtUtc).ThenBy(r => r.Id)
            .Take(1000).ToListAsync(ct);
        if (rows.Count == 0) return null;

        var types = rows.Select(r => r.EventType).ToHashSet();
        var outcome = types.Overlaps(Established) ? "Established"
            : types.Overlaps(Policy) ? "PolicyRejected"
            : types.Overlaps(InfraFail) ? "Failed"
            : types.Overlaps(Ended) ? "Cancelled" : "Incomplete";

        var servers = rows.Select(r => r.ServerId).Concat(rows.SelectMany(r => r.Attempts).Select(a => a.ServerId))
            .Where(s => s != null).Select(s => s!.Value).Distinct().ToList();

        return new ClientDiagnosticSessionDto
        {
            ConnectionSessionId = connectionSessionId,
            FirstEventUtc = rows.Min(r => r.OccurredAtUtc),
            LastEventUtc = rows.Max(r => r.OccurredAtUtc),
            ReportCount = rows.Count,
            Outcome = outcome,
            Recovered = types.Contains(W.EventTypes.ReconnectSucceeded) || types.Contains(W.EventTypes.FailoverSucceeded) ||
                        rows.Any(r => r.Recovered == true),
            ServersTried = servers,
            Events = rows.Select(r => ToDto(r, includeDetails: true)).ToList()
        };
    }

    private static ClientDiagnosticReportDto ToDto(ClientDiagnosticReport r, bool includeDetails)
    {
        var dto = new ClientDiagnosticReportDto
        {
            Id = r.Id, ReportId = r.ReportId, ConnectionSessionId = r.ConnectionSessionId, AttemptId = r.AttemptId,
            SequenceNumber = r.SequenceNumber, InstallationId = r.InstallationId, UserId = r.UserId,
            OccurredAtUtc = r.OccurredAtUtc, ReceivedAtUtc = r.ReceivedAtUtc, EventType = r.EventType, Severity = r.Severity,
            Platform = r.Platform, ClientVersion = r.ClientVersion, BuildNumber = r.BuildNumber, OsVersion = r.OsVersion,
            Architecture = r.Architecture, DeviceModel = r.DeviceModel, EngineVersion = r.EngineVersion,
            NetworkType = r.NetworkType, InternetAvailable = r.InternetAvailable, BackendAvailable = r.BackendAvailable,
            CountryCode = r.CountryCode, Asn = r.Asn, NetworkAttributionSource = r.NetworkAttributionSource,
            NetworkAttributionConfidence = r.NetworkAttributionConfidence, ServerId = r.ServerId, Protocol = r.Protocol,
            Transport = r.Transport, SelectionMode = r.SelectionMode, ConnectedDurationMs = r.ConnectedDurationMs,
            FailureStage = r.FailureStage, FailureReason = r.FailureReason, NativeErrorCode = r.NativeErrorCode,
            UserInitiated = r.UserInitiated, Recovered = r.Recovered, SameServerAttempts = r.SameServerAttempts,
            AlternativeServerAttempts = r.AlternativeServerAttempts, OriginalServerId = r.OriginalServerId,
            NewServerId = r.NewServerId, RecoveryDurationMs = r.RecoveryDurationMs, SchemaVersion = r.SchemaVersion
        };

        if (includeDetails)
        {
            dto.Attempts = r.Attempts.OrderBy(a => a.Ordinal).Select(a => new ConnectionAttemptDto
            {
                AttemptId = a.AttemptId, ServerId = a.ServerId, Protocol = a.Protocol, Transport = a.Transport,
                Stage = a.Stage, Result = a.Result, Reason = a.Reason, DurationMs = a.DurationMs
            }).ToList();

            if (!string.IsNullOrEmpty(r.Details))
            {
                try
                {
                    var d = JObject.Parse(r.Details);
                    if (d["timeline"] is JArray tl)
                    {
                        dto.Timeline = tl.OfType<JObject>().Select(t => new ConnectionTimelineEventDto
                        {
                            OffsetMs = t.Value<long?>("o") ?? 0,
                            EventType = t.Value<string>("e") ?? string.Empty,
                            Stage = t.Value<string>("s"),
                            Reason = t.Value<string>("r"),
                            ServerId = t.Value<int?>("v")
                        }).ToList();
                    }
                }
                catch (JsonException)
                {
                    // Details is always written by this backend; ignore anything unexpected.
                }
            }
        }
        return dto;
    }

    // ---------------- servers ----------------

    /// <summary>Per-server stats cost one grouped query per metric for ALL selected servers (never per server). The list is the busiest servers only.</summary>
    private const int MaxServersInList = 25;
    private const int TopOutputItems = 10;

    public async Task<ClientDiagnosticServerListDto> GetServersAsync(ClientDiagnosticQuery f, CancellationToken ct)
    {
        var (from, to) = ResolveRange(f);
        var q = Filtered(f, from, to, ignoreServer: true);
        var ids = await q.SelectMany(r => r.Attempts).Where(a => a.ServerId != null)
            .GroupBy(a => a.ServerId!.Value)
            .Select(g => new { Id = g.Key, N = g.Count() })
            .OrderByDescending(x => x.N).ThenBy(x => x.Id).Take(MaxServersInList).Select(x => x.Id).ToListAsync(ct);

        var list = new ClientDiagnosticServerListDto { FromUtc = from, ToUtc = to };
        if (ids.Count > 0)
            list.Items.AddRange(await BuildServerStatsAsync(ids, f, from, to, ct));
        return list;
    }

    public async Task<ClientDiagnosticServerStatsDto?> GetServerAsync(int serverId, ClientDiagnosticQuery f, CancellationToken ct)
    {
        var (from, to) = ResolveRange(f);
        var stats = (await BuildServerStatsAsync([serverId], f, from, to, ct))[0];
        return stats.Attempts == 0 && !stats.ServerExists ? null : stats;
    }

    private sealed record ServerCounts(int? ServerId, int Succeeded, int Failed, int Installs, int FailedInstalls, int SucceededInstalls);
    private sealed record KeyCount<TKey>(int? ServerId, TKey Key, int N);
    private sealed record FailoverCount(int? ServerId, int Sessions);

    /// <summary>
    /// Everything about N servers in a fixed number of SQL round trips (counts, ASN/country/stage/reason groups, failover, metadata,
    /// history). Totals and distinct counts always come from the COMPLETE filtered data; only the output lists are cut to the top N.
    /// The DbContext is used strictly sequentially.
    /// </summary>
    private async Task<List<ClientDiagnosticServerStatsDto>> BuildServerStatsAsync(IReadOnlyList<int> ids, ClientDiagnosticQuery f,
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var reports = Filtered(f, from, to, ignoreServer: true);
        // One row per stored attempt of the selected servers, with the owning report's installation/network columns.
        var rows = reports.SelectMany(r => r.Attempts, (r, a) => new
        {
            a.ServerId, a.Result, a.Stage, a.Reason, r.InstallationId, r.Asn, r.CountryCode
        }).Where(x => x.ServerId != null && ids.Contains(x.ServerId.Value) &&
                      (x.Result == W.AttemptResults.Succeeded || x.Result == W.AttemptResults.Failed));
        var failedRows = rows.Where(x => x.Result == W.AttemptResults.Failed);

        // 1) counts + distinct installations (COUNT(DISTINCT CASE ...) ignores NULL, i.e. anonymous reports)
        var counts = (await rows.GroupBy(x => x.ServerId)
            .Select(g => new ServerCounts(g.Key,
                g.Count(x => x.Result == W.AttemptResults.Succeeded),
                g.Count(x => x.Result == W.AttemptResults.Failed),
                g.Select(x => x.InstallationId).Distinct().Count(),
                g.Select(x => x.Result == W.AttemptResults.Failed ? x.InstallationId : null).Distinct().Count(),
                g.Select(x => x.Result == W.AttemptResults.Succeeded ? x.InstallationId : null).Distinct().Count()))
            .ToListAsync(ct)).ToDictionary(c => c.ServerId!.Value);

        // 2-5) failure groups (complete, per server)
        var asnGroups = (await failedRows.Where(x => x.Asn != null).GroupBy(x => new { x.ServerId, Asn = x.Asn!.Value })
            .Select(g => new KeyCount<int>(g.Key.ServerId, g.Key.Asn, g.Count())).ToListAsync(ct)).ToLookup(x => x.ServerId!.Value);
        var countryGroups = (await failedRows.Where(x => x.CountryCode != null).GroupBy(x => new { x.ServerId, Country = x.CountryCode! })
            .Select(g => new KeyCount<string>(g.Key.ServerId, g.Key.Country, g.Count())).ToListAsync(ct)).ToLookup(x => x.ServerId!.Value);
        var stageGroups = (await failedRows.Where(x => x.Stage != null).GroupBy(x => new { x.ServerId, Stage = x.Stage! })
            .Select(g => new KeyCount<string>(g.Key.ServerId, g.Key.Stage, g.Count())).ToListAsync(ct)).ToLookup(x => x.ServerId!.Value);
        var reasonGroups = (await failedRows.Where(x => x.Reason != null).GroupBy(x => new { x.ServerId, Reason = x.Reason! })
            .Select(g => new KeyCount<string>(g.Key.ServerId, g.Key.Reason, g.Count())).ToListAsync(ct)).ToLookup(x => x.ServerId!.Value);

        // 6-7) failover: logical sessions (reports without a session count one each)
        var away = (await reports.Where(r => r.OriginalServerId != null && ids.Contains(r.OriginalServerId.Value) && FailoverEvents.Contains(r.EventType))
            .GroupBy(r => r.OriginalServerId)
            .Select(g => new
            {
                Server = g.Key,
                Any = g.Where(r => r.ConnectionSessionId != null).Select(r => r.ConnectionSessionId).Distinct().Count() + g.Count(r => r.ConnectionSessionId == null),
                Ok = g.Where(r => r.EventType == W.EventTypes.FailoverSucceeded && r.ConnectionSessionId != null).Select(r => r.ConnectionSessionId).Distinct().Count()
                     + g.Count(r => r.EventType == W.EventTypes.FailoverSucceeded && r.ConnectionSessionId == null)
            }).ToListAsync(ct)).ToDictionary(x => x.Server!.Value);
        var arrivals = (await reports.Where(r => r.NewServerId != null && ids.Contains(r.NewServerId.Value) && r.EventType == W.EventTypes.FailoverSucceeded)
            .GroupBy(r => r.NewServerId)
            .Select(g => new FailoverCount(g.Key,
                g.Where(r => r.ConnectionSessionId != null).Select(r => r.ConnectionSessionId).Distinct().Count() + g.Count(r => r.ConnectionSessionId == null)))
            .ToListAsync(ct)).ToDictionary(x => x.ServerId!.Value, x => x.Sessions);

        // 8) server metadata (current), one query
        var servers = (await db.VpnServers.AsNoTracking().Where(s => ids.Contains(s.Id))
            .Select(s => new
            {
                s.Id, s.ServerName, s.IsOnline, s.IsAvailableByExternalProbe, s.IsAvailabilityCheckEnabled, s.IsDeleted, s.ExternalProbeCheckedAtUtc
            }).ToListAsync(ct)).ToDictionary(s => s.Id);

        // 9) stored availability history: the last snapshot before the range (it describes the range start) plus all inside it
        var a = settings.Current.Availability;
        var lookback = from - TimeSpan.FromHours(a.SnapshotHeartbeatHours * 2.0);
        var history = (await db.ClientDiagnosticServerAvailabilitySnapshots.AsNoTracking()
                .Where(s => ids.Contains(s.VpnServerId) && s.ObservedAtUtc >= lookback && s.ObservedAtUtc < to)
                .ToListAsync(ct))
            .ToLookup(s => s.VpnServerId);

        var now = timeProvider.GetUtcNow();
        var result = new List<ClientDiagnosticServerStatsDto>(ids.Count);
        foreach (var id in ids)
        {
            counts.TryGetValue(id, out var c);
            var succeeded = c?.Succeeded ?? 0;
            var failed = c?.Failed ?? 0;
            var asns = asnGroups[id].ToList();
            var countries = countryGroups[id].ToList();
            var asnTotal = asns.Sum(x => (long)x.N);
            var countryTotal = countries.Sum(x => (long)x.N);
            var topAsn = asns.Count == 0 ? 0 : asns.Max(x => x.N);
            var topCountry = countries.Count == 0 ? 0 : countries.Max(x => x.N);
            away.TryGetValue(id, out var fo);
            servers.TryGetValue(id, out var server);
            var exists = server is { IsDeleted: false };

            var evidenceHistory = ClientDiagnosticsServerHistory.Evaluate(history[id].ToList(), from, to, now, a);
            if (evidenceHistory.Source == ClientDiagnosticsServerHistory.SourceNone && exists)
                evidenceHistory = ClientDiagnosticsServerHistory.CurrentFallback(server!.IsOnline, server.IsAvailabilityCheckEnabled,
                    server.IsAvailableByExternalProbe, server.ExternalProbeCheckedAtUtc, to, now, a);

            var evidence = new ServerAvailabilityEvidence
            {
                Attempts = succeeded + failed, Succeeded = succeeded, Failed = failed,
                Installations = c?.Installs ?? 0, FailedInstallations = c?.FailedInstalls ?? 0, SucceededInstallations = c?.SucceededInstalls ?? 0,
                FailuresWithAsn = asnTotal, TopFailureAsnShare = asnTotal == 0 ? null : (double)topAsn / asnTotal,
                FailuresWithCountry = countryTotal, TopFailureCountryShare = countryTotal == 0 ? null : (double)topCountry / countryTotal,
                ServerReportsOnline = evidenceHistory.ServerOnline,
                RfProbeReportsAvailable = evidenceHistory.RfProbeAvailable,
                HistorySource = evidenceHistory.Source,
                FailoverAwaySucceeded = fo?.Ok ?? 0
            };

            var availability = ClientDiagnosticsAvailabilityClassifier.Classify(evidence, a);
            availability.HistoricalEvidence = new ClientDiagnosticHistoricalEvidenceDto
            {
                Source = evidenceHistory.Source,
                Coverage = evidenceHistory.Coverage,
                FirstObservationUtc = evidenceHistory.FirstObservationUtc,
                LastObservationUtc = evidenceHistory.LastObservationUtc,
                OnlineShare = evidenceHistory.OnlineShare,
                RfProbeUnavailableShare = evidenceHistory.RfProbeUnavailableShare
            };
            availability.CurrentHealth = BuildCurrentHealth(server is null ? null : new CurrentServer(server.IsOnline, server.IsAvailableByExternalProbe,
                server.IsAvailabilityCheckEnabled, server.IsDeleted, server.ExternalProbeCheckedAtUtc), now, a);

            result.Add(new ClientDiagnosticServerStatsDto
            {
                ServerId = id,
                ServerName = exists ? server!.ServerName : null,
                ServerExists = exists,
                Attempts = succeeded + failed, Succeeded = succeeded, Failed = failed,
                FailureRate = succeeded + failed == 0 ? null : (double)failed / (succeeded + failed),
                DistinctInstallations = c?.Installs ?? 0,
                DistinctAsns = asns.Count, DistinctCountries = countries.Count,
                FailuresWithAsn = asnTotal, FailuresWithCountry = countryTotal,
                TopFailureAsnShare = evidence.TopFailureAsnShare, TopFailureCountryShare = evidence.TopFailureCountryShare,
                TopFailureAsns = Top(asns.Select(x => (x.Key.ToString(), x.N))),
                TopFailureCountries = Top(countries.Select(x => (x.Key, x.N))),
                FailoverAwayCount = fo?.Any ?? 0,
                FailoverSucceededToThisServer = arrivals.GetValueOrDefault(id),
                FailureStages = Top(stageGroups[id].Select(x => (x.Key, x.N))),
                FailureReasons = Top(reasonGroups[id].Select(x => (x.Key, x.N))),
                Availability = availability
            });
        }
        return result;
    }

    internal sealed record CurrentServer(bool IsOnline, bool ProbeAvailable, bool MonitoringEnabled, bool IsDeleted, DateTimeOffset? ProbeCheckedAtUtc);

    /// <summary>Current monitoring state, kept apart from the historical evidence. A probe older than the staleness limit is flagged and not trusted.</summary>
    internal static ClientDiagnosticCurrentHealthDto BuildCurrentHealth(CurrentServer? s, DateTimeOffset now, ClientDiagnosticsAvailabilityOptions a)
    {
        if (s is null || s.IsDeleted)
            return new ClientDiagnosticCurrentHealthDto { Exists = false };

        var age = s.ProbeCheckedAtUtc is { } c ? (long?)Math.Max(0, (now - c).TotalSeconds) : null;
        var stale = s.MonitoringEnabled && (age is null || age > a.ProbeStaleAfterMinutes * 60L);
        return new ClientDiagnosticCurrentHealthDto
        {
            Exists = true,
            IsOnline = s.IsOnline,
            AvailabilityMonitoringEnabled = s.MonitoringEnabled,
            RfProbeAvailable = s.MonitoringEnabled && !stale ? s.ProbeAvailable : null,
            ProbeCheckedAtUtc = s.ProbeCheckedAtUtc,
            ProbeAgeSeconds = age,
            ProbeIsStale = stale
        };
    }

    private static List<ClientDiagnosticCountDto> Top(IEnumerable<(string Key, int N)> items) =>
        items.OrderByDescending(x => x.N).ThenBy(x => x.Key, StringComparer.Ordinal).Take(TopOutputItems)
            .Select(x => new ClientDiagnosticCountDto { Key = x.Key, Count = x.N }).ToList();

    // ---------------- failures / failover ----------------

    public async Task<ClientDiagnosticFailureStatsDto> GetFailuresAsync(ClientDiagnosticQuery f, CancellationToken ct)
    {
        var (from, to) = ResolveRange(f);
        var q = Filtered(f, from, to);
        var infra = q.Where(r => r.FailureReason != null && !NonInfraReasons.Contains(r.FailureReason) && r.EventType != W.EventTypes.UserCancelled);

        return new ClientDiagnosticFailureStatsDto
        {
            FromUtc = from, ToUtc = to,
            ByStage = await TopAsync(infra.Where(r => r.FailureStage != null).GroupBy(r => r.FailureStage!)
                .Select(g => new ClientDiagnosticCountDto { Key = g.Key, Count = g.Count() }), 20, ct),
            ByReason = await TopAsync(infra.GroupBy(r => r.FailureReason!)
                .Select(g => new ClientDiagnosticCountDto { Key = g.Key, Count = g.Count() }), 20, ct),
            ByNetworkType = await TopAsync(infra.Where(r => r.NetworkType != null).GroupBy(r => r.NetworkType!)
                .Select(g => new ClientDiagnosticCountDto { Key = g.Key, Count = g.Count() }), 20, ct),
            ByCountry = await TopAsync(infra.Where(r => r.CountryCode != null).GroupBy(r => r.CountryCode!)
                .Select(g => new ClientDiagnosticCountDto { Key = g.Key, Count = g.Count() }), 20, ct),
            ByAsn = await TopAsync(infra.Where(r => r.Asn != null).GroupBy(r => r.Asn!.Value)
                .Select(g => new ClientDiagnosticCountDto { Key = g.Key.ToString(), Count = g.Count() }), 20, ct),
            ByServer = await TopAsync(infra.Where(r => r.ServerId != null).GroupBy(r => r.ServerId!.Value)
                .Select(g => new ClientDiagnosticCountDto { Key = g.Key.ToString(), Count = g.Count() }), 20, ct),
            ExcludedNonInfrastructure = await TopAsync(q.Where(r => r.FailureReason != null && NonInfraReasons.Contains(r.FailureReason))
                .GroupBy(r => r.FailureReason!).Select(g => new ClientDiagnosticCountDto { Key = g.Key, Count = g.Count() }), 20, ct)
        };
    }

    public async Task<ClientDiagnosticFailoverStatsDto> GetFailoverAsync(ClientDiagnosticQuery f, CancellationToken ct)
    {
        var (from, to) = ResolveRange(f);
        var q = Filtered(f, from, to);
        var recoveryEvents = ReconnectEvents.Concat(FailoverEvents).ToArray();
        return new ClientDiagnosticFailoverStatsDto
        {
            FromUtc = from, ToUtc = to,
            SessionsWithRecoveryActivity = await q.Where(r => recoveryEvents.Contains(r.EventType) && r.ConnectionSessionId != null)
                .Select(r => r.ConnectionSessionId).Distinct().CountAsync(ct),
            ReconnectSuccessRate = await RecoveryRatioAsync(q, W.EventTypes.ReconnectSucceeded, W.EventTypes.ReconnectFailed,
                "Sessions with a ReconnectSucceeded / sessions with a ReconnectSucceeded or ReconnectFailed.", ct),
            FailoverSuccessRate = await RecoveryRatioAsync(q, W.EventTypes.FailoverSucceeded, W.EventTypes.FailoverFailed,
                "Sessions with a FailoverSucceeded / sessions with a FailoverSucceeded or FailoverFailed.", ct),
            AllServersFailed = await CountSessionsOrReportsAsync(q.Where(r => r.EventType == W.EventTypes.AllServersFailed), ct),
            RecoveryBudgetExhausted = await CountSessionsOrReportsAsync(q.Where(r => r.EventType == W.EventTypes.RecoveryBudgetExhausted), ct),
            AvgRecoveryDurationMs = await q.Where(r => r.RecoveryDurationMs != null && r.Recovered == true)
                .Select(r => (double?)r.RecoveryDurationMs).AverageAsync(ct),
            AvgSameServerAttempts = await q.Where(r => r.SameServerAttempts != null).Select(r => (double?)r.SameServerAttempts).AverageAsync(ct),
            AvgAlternativeServerAttempts = await q.Where(r => r.AlternativeServerAttempts != null).Select(r => (double?)r.AlternativeServerAttempts).AverageAsync(ct)
        };
    }

    // ---------------- versions / networks ----------------

    public async Task<ClientDiagnosticVersionListDto> GetVersionsAsync(ClientDiagnosticQuery f, CancellationToken ct)
    {
        var (from, to) = ResolveRange(f);
        var q = Filtered(f, from, to);
        var pairs = await q.GroupBy(r => new { r.Platform, r.ClientVersion })
            .Select(g => new { g.Key.Platform, g.Key.ClientVersion, Reports = g.Count() })
            .OrderByDescending(x => x.Reports).Take(40).ToListAsync(ct);

        var result = new ClientDiagnosticVersionListDto { FromUtc = from, ToUtc = to };
        foreach (var p in pairs)
        {
            var scoped = q.Where(r => r.Platform == p.Platform && r.ClientVersion == p.ClientVersion);
            var s = await CountSessionsAsync(scoped, from, to, ct);
            result.Items.Add(new ClientDiagnosticVersionStatsDto
            {
                Platform = p.Platform, ClientVersion = p.ClientVersion, Reports = p.Reports,
                Sessions = s.Sessions, EstablishedSessions = s.Established, FailedSessions = s.Failed,
                FailureRate = s.Established + s.Failed == 0 ? null : (double)s.Failed / (s.Established + s.Failed),
                DistinctInstallations = await scoped.Where(r => r.InstallationId != null).Select(r => r.InstallationId).Distinct().CountAsync(ct)
            });
        }
        return result;
    }

    public async Task<ClientDiagnosticNetworkAvailabilityDto> GetNetworkAvailabilityAsync(ClientDiagnosticQuery f, CancellationToken ct)
    {
        var (from, to) = ResolveRange(f);
        var q = Filtered(f, from, to);
        var buckets = await q.GroupBy(r => new { Net = r.NetworkType ?? "Unknown", r.CountryCode })
            .Select(g => new
            {
                g.Key.Net, g.Key.CountryCode, Reports = g.Count(),
                NoBackend = g.Count(r => r.BackendAvailable == false),
                NoInternet = g.Count(r => r.InternetAvailable == false)
            }).OrderByDescending(x => x.Reports).Take(40).ToListAsync(ct);

        var result = new ClientDiagnosticNetworkAvailabilityDto { FromUtc = from, ToUtc = to };
        foreach (var b in buckets)
        {
            var net = b.Net;
            var cc = b.CountryCode;
            var scoped = q.Where(r => (r.NetworkType ?? "Unknown") == net && r.CountryCode == cc);
            var s = await CountSessionsAsync(scoped, from, to, ct);
            result.Items.Add(new ClientDiagnosticNetworkBucketDto
            {
                NetworkType = net, CountryCode = cc, Reports = b.Reports, Sessions = s.Sessions,
                EstablishedSessions = s.Established, FailedSessions = s.Failed,
                FailureRate = s.Established + s.Failed == 0 ? null : (double)s.Failed / (s.Established + s.Failed),
                BackendUnreachableReports = b.NoBackend, InternetUnavailableReports = b.NoInternet
            });
        }
        return result;
    }

    // ---------------- time series ----------------

    public async Task<ClientDiagnosticTimeSeriesDto> GetTimeSeriesAsync(ClientDiagnosticQuery f, CancellationToken ct)
    {
        var (from, to) = ResolveRange(f);
        var hourly = !string.Equals(f.Bucket, "day", StringComparison.OrdinalIgnoreCase);
        if (hourly && to - from > TimeSpan.FromDays(14))
            throw new ClientDiagnosticsRangeException("Hourly buckets are limited to 14 days; use bucket=day.");

        var q = Filtered(f, from, to);
        // Integer date parts (date_part) translate and materialize reliably on Npgsql; buckets are assembled client-side.
        var rows = hourly
            ? await q.GroupBy(r => new { r.OccurredAtUtc.UtcDateTime.Year, r.OccurredAtUtc.UtcDateTime.Month, r.OccurredAtUtc.UtcDateTime.Day, r.OccurredAtUtc.UtcDateTime.Hour })
                .Select(g => new RowRaw(g.Key.Year, g.Key.Month, g.Key.Day, g.Key.Hour, g.Count(),
                    g.Count(r => Established.Contains(r.EventType)),
                    g.Count(r => InfraFail.Contains(r.EventType)),
                    g.Count(r => UnexpectedDisc.Contains(r.EventType)),
                    g.Count(r => r.EventType == W.EventTypes.FailoverSucceeded)))
                .ToListAsync(ct)
            : await q.GroupBy(r => new { r.OccurredAtUtc.UtcDateTime.Year, r.OccurredAtUtc.UtcDateTime.Month, r.OccurredAtUtc.UtcDateTime.Day })
                .Select(g => new RowRaw(g.Key.Year, g.Key.Month, g.Key.Day, 0, g.Count(),
                    g.Count(r => Established.Contains(r.EventType)),
                    g.Count(r => InfraFail.Contains(r.EventType)),
                    g.Count(r => UnexpectedDisc.Contains(r.EventType)),
                    g.Count(r => r.EventType == W.EventTypes.FailoverSucceeded)))
                .ToListAsync(ct);
        var buckets = rows
            .Select(r => new Row(new DateTime(r.Year, r.Month, r.Day, r.Hour, 0, 0, DateTimeKind.Utc), r.Reports, r.Est, r.Fail, r.Disc, r.Fo))
            .OrderBy(r => r.Bucket).ToList();

        return new ClientDiagnosticTimeSeriesDto
        {
            FromUtc = from, ToUtc = to, Bucket = hourly ? "Hour" : "Day",
            Points = buckets.Select(r => new ClientDiagnosticTimeSeriesPointDto
            {
                BucketStartUtc = new DateTimeOffset(DateTime.SpecifyKind(r.Bucket, DateTimeKind.Utc)),
                Reports = r.Reports, Established = r.Est, Failures = r.Fail, Disconnections = r.Disc, Failovers = r.Fo
            }).ToList()
        };
    }

    private sealed record RowRaw(int Year, int Month, int Day, int Hour, int Reports, int Est, int Fail, int Disc, int Fo);
    private sealed record Row(DateTime Bucket, int Reports, int Est, int Fail, int Disc, int Fo);
}
