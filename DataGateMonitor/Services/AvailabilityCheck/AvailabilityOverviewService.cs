using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.AvailabilityCheck.Dto;
using DataGateMonitor.SharedModels.DataGateMonitor.AvailabilityCheck.Responses;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.Services.AvailabilityCheck;

public interface IAvailabilityOverviewService
{
    Task<AvailabilityOverviewResponse> GetAsync(DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct);
}

/// <summary>How many servers were created and lost over a period, and why. Days are UTC.</summary>
public sealed class AvailabilityOverviewService(ApplicationDbContext db) : IAvailabilityOverviewService
{
    public const int DefaultDays = 30;

    public async Task<AvailabilityOverviewResponse> GetAsync(
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var toUtc = (to ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var fromUtc = (from ?? toUtc.AddDays(-DefaultDays)).ToUniversalTime();

        var created = await db.VpnServers.AsNoTracking()
            .Where(s => !s.IsExcludedFromStatistics && s.CreateDate >= fromUtc && s.CreateDate <= toUtc)
            .Select(s => s.CreateDate)
            .ToListAsync(ct);

        // Deleted servers stay in the report: a blocked server is usually removed right after.
        var rows = await (
                from incident in db.AvailabilityIncidents.AsNoTracking()
                join server in db.VpnServers.AsNoTracking() on incident.VpnServerId equals server.Id
                where !server.IsExcludedFromStatistics
                      && incident.StartedAtUtc >= fromUtc && incident.StartedAtUtc <= toUtc
                orderby incident.StartedAtUtc descending
                select new { incident, server.ServerName, server.CreateDate, server.IsDeleted })
            .ToListAsync(ct);

        var items = rows.Select(r => new AvailabilityIncidentDto
        {
            Id = r.incident.Id,
            VpnServerId = r.incident.VpnServerId,
            ServerName = r.ServerName,
            ApiUrl = r.incident.ApiUrl,
            ServerCreatedAtUtc = r.CreateDate,
            IsServerDeleted = r.IsDeleted,
            StartedAtUtc = r.incident.StartedAtUtc,
            RecoveredAtUtc = r.incident.RecoveredAtUtc,
            ServerAgeHours = Math.Round((r.incident.StartedAtUtc - r.CreateDate).TotalHours, 1),
            Cause = r.incident.Cause,
            Verdict = r.incident.Verdict,
            Summary = r.incident.Summary,
        }).ToList();

        // A block that lifted was a blip; a server counts once, at its first block in the period.
        var blocked = items
            .Where(i => i.Verdict == AvailabilityIncidentVerdict.BlockedForProbe && i.RecoveredAtUtc is null)
            .GroupBy(i => i.VpnServerId)
            .Select(g => g.MinBy(i => i.StartedAtUtc)!)
            .ToList();

        var days = new List<AvailabilityOverviewDayDto>();
        for (var day = DateOnly.FromDateTime(fromUtc.UtcDateTime);
             day <= DateOnly.FromDateTime(toUtc.UtcDateTime);
             day = day.AddDays(1))
        {
            days.Add(new AvailabilityOverviewDayDto
            {
                Date = day,
                ServersCreated = created.Count(c => DateOnly.FromDateTime(c.UtcDateTime) == day),
                Incidents = items.Count(i => DateOnly.FromDateTime(i.StartedAtUtc.UtcDateTime) == day),
                Blocked = blocked.Count(i => DateOnly.FromDateTime(i.StartedAtUtc.UtcDateTime) == day),
            });
        }

        return new AvailabilityOverviewResponse
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            ServersCreated = created.Count,
            Incidents = items.Count,
            BlockedServers = blocked.Count,
            MedianHoursToBlock = Median(blocked.Select(i => i.ServerAgeHours)),
            ByVerdict = items.GroupBy(i => i.Verdict).ToDictionary(g => g.Key, g => g.Count()),
            ByCause = items.GroupBy(i => i.Cause).ToDictionary(g => g.Key, g => g.Count()),
            Days = days,
            Items = items,
        };
    }

    private static double? Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0)
            return null;
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : Math.Round((sorted[mid - 1] + sorted[mid]) / 2, 1);
    }
}
