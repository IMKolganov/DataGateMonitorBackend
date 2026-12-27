using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.Services.ClientDiagnostics;

public interface IClientDiagnosticsAvailabilitySnapshotService
{
    /// <returns>Number of snapshot rows written.</returns>
    Task<int> RecordAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Copies what the EXISTING monitoring already stores on VpnServers (online flag, RF probe result and its time) into the
/// diagnostics-owned snapshot table, so past ranges can be judged later. Read-only with respect to monitoring: it never writes
/// to VpnServers and the monitoring code is untouched. Rows are written when a server's state changes and at least once per
/// heartbeat interval otherwise (change-only storage: a few hundred rows per day for hundreds of servers).
/// </summary>
public sealed class ClientDiagnosticsAvailabilitySnapshotService(
    ApplicationDbContext db,
    IClientDiagnosticsSettings settings,
    TimeProvider timeProvider) : IClientDiagnosticsAvailabilitySnapshotService
{
    public async Task<int> RecordAsync(CancellationToken cancellationToken)
    {
        var o = settings.Current;
        if (!o.Enabled || !o.Availability.SnapshotEnabled)
            return 0;

        var now = timeProvider.GetUtcNow();
        var servers = await db.VpnServers.AsNoTracking()
            .Select(s => new
            {
                s.Id, s.IsOnline, s.IsAvailabilityCheckEnabled, s.IsAvailableByExternalProbe, s.ExternalProbeCheckedAtUtc, s.IsDeleted
            })
            .ToListAsync(cancellationToken);
        if (servers.Count == 0)
            return 0;

        var since = now - TimeSpan.FromHours(o.Availability.SnapshotHeartbeatHours);
        var recent = await db.ClientDiagnosticServerAvailabilitySnapshots.AsNoTracking()
            .Where(x => x.ObservedAtUtc >= since)
            .ToListAsync(cancellationToken);
        var latest = recent.GroupBy(x => x.VpnServerId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.ObservedAtUtc).First());

        var written = 0;
        foreach (var s in servers)
        {
            if (latest.TryGetValue(s.Id, out var prev) &&
                prev.IsOnline == s.IsOnline && prev.MonitoringEnabled == s.IsAvailabilityCheckEnabled &&
                prev.ProbeAvailable == s.IsAvailableByExternalProbe && prev.IsDeleted == s.IsDeleted)
                continue;

            db.ClientDiagnosticServerAvailabilitySnapshots.Add(new ClientDiagnosticServerAvailabilitySnapshot
            {
                VpnServerId = s.Id,
                ObservedAtUtc = now,
                IsOnline = s.IsOnline,
                MonitoringEnabled = s.IsAvailabilityCheckEnabled,
                ProbeAvailable = s.IsAvailableByExternalProbe,
                ProbeCheckedAtUtc = s.ExternalProbeCheckedAtUtc,
                IsDeleted = s.IsDeleted
            });
            written++;
        }

        if (written > 0)
            await db.SaveChangesAsync(cancellationToken);
        return written;
    }
}
