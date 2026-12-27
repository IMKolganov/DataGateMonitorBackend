using DataGateMonitor.Configurations;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.ClientDiagnostics;

namespace DataGateMonitor.Services.ClientDiagnostics;

/// <summary>What the stored snapshots say about one server over a requested range.</summary>
public sealed record ServerHistoryEvidence(
    string Source,
    double Coverage,
    DateTimeOffset? FirstObservationUtc,
    DateTimeOffset? LastObservationUtc,
    double? OnlineShare,
    double? RfProbeUnavailableShare,
    bool? ServerOnline,
    bool? RfProbeAvailable)
{
    public static ServerHistoryEvidence None { get; } = new("None", 0, null, null, null, null, null, null);
}

/// <summary>
/// Pure evaluation of stored availability snapshots. Never invents data: a range without observations is Unknown (nulls),
/// a disabled-monitoring or stale probe contributes nothing to the RF evidence, and current state is only used as an explicit,
/// labelled fallback for ranges that end "now".
/// </summary>
public static class ClientDiagnosticsServerHistory
{
    public const string SourceNone = "None";
    public const string SourceHistory = "SnapshotHistory";
    public const string SourceCurrentFallback = "CurrentFallback";

    /// <param name="snapshots">Snapshots of ONE server, any order. Include the last one before <paramref name="from"/> (it describes the start of the range).</param>
    public static ServerHistoryEvidence Evaluate(
        IReadOnlyCollection<ClientDiagnosticServerAvailabilitySnapshot> snapshots,
        DateTimeOffset from, DateTimeOffset to, DateTimeOffset now,
        ClientDiagnosticsAvailabilityOptions o)
    {
        var rangeEnd = to < now ? to : now;
        var rangeSeconds = (rangeEnd - from).TotalSeconds;
        if (snapshots.Count == 0 || rangeSeconds <= 0)
            return ServerHistoryEvidence.None;

        var ordered = snapshots.OrderBy(s => s.ObservedAtUtc).ToList();
        var maxHold = TimeSpan.FromHours(o.SnapshotHeartbeatHours * 2.0);
        var stale = TimeSpan.FromMinutes(o.ProbeStaleAfterMinutes);

        double observed = 0, online = 0, probeObserved = 0, probeDown = 0;
        DateTimeOffset? first = null, last = null;

        for (var i = 0; i < ordered.Count; i++)
        {
            var row = ordered[i];
            if (row.IsDeleted)
                continue;                           // a deleted server has no state to observe
            var holdEnd = row.ObservedAtUtc + maxHold;
            var end = i + 1 < ordered.Count ? ordered[i + 1].ObservedAtUtc : rangeEnd;
            if (end > holdEnd) end = holdEnd;       // a snapshot is not stretched across a recording gap
            if (end > rangeEnd) end = rangeEnd;
            var start = row.ObservedAtUtc < from ? from : row.ObservedAtUtc;
            var seconds = (end - start).TotalSeconds;
            if (seconds <= 0)
                continue;

            observed += seconds;
            first ??= start;
            last = end;
            if (row.IsOnline)
                online += seconds;

            var probeFresh = row.MonitoringEnabled && row.ProbeCheckedAtUtc is { } checkedAt &&
                             row.ObservedAtUtc - checkedAt <= stale;
            if (probeFresh)
            {
                probeObserved += seconds;
                if (!row.ProbeAvailable)
                    probeDown += seconds;
            }
        }

        if (observed <= 0)
            return ServerHistoryEvidence.None;

        var coverage = Math.Min(1.0, observed / rangeSeconds);
        double? onlineShare = online / observed;
        double? probeShare = probeObserved > 0 ? probeDown / probeObserved : null;

        var enough = coverage >= o.MinHistoryCoverage;
        bool? serverOnline = enough ? !((1 - onlineShare) >= o.HistoricalUnavailableShare) : null;
        bool? rfAvailable = enough && probeShare is not null ? !(probeShare >= o.HistoricalUnavailableShare) : null;
        return new ServerHistoryEvidence(SourceHistory, coverage, first, last, onlineShare, probeShare, serverOnline, rfAvailable);
    }

    /// <summary>Current state as evidence, only for ranges that end now and only when the probe is fresh.</summary>
    public static ServerHistoryEvidence CurrentFallback(
        bool online, bool monitoringEnabled, bool probeAvailable, DateTimeOffset? probeCheckedAtUtc,
        DateTimeOffset to, DateTimeOffset now, ClientDiagnosticsAvailabilityOptions o)
    {
        if (o.CurrentFallbackWindowMinutes <= 0 || now - to > TimeSpan.FromMinutes(o.CurrentFallbackWindowMinutes))
            return ServerHistoryEvidence.None;

        var fresh = monitoringEnabled && probeCheckedAtUtc is { } c && now - c <= TimeSpan.FromMinutes(o.ProbeStaleAfterMinutes);
        bool? rf = fresh ? probeAvailable : null;
        return new ServerHistoryEvidence(SourceCurrentFallback, 0, null, probeCheckedAtUtc, online ? 1.0 : 0.0,
            rf is null ? null : (rf.Value ? 0.0 : 1.0), online, rf);
    }
}
