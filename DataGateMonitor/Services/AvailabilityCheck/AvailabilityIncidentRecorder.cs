using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.Serialization;
using DataGateMonitor.SharedModels.DataGateMonitor.AvailabilityCheck.Dto;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.Services.AvailabilityCheck;

public interface IAvailabilityIncidentRecorder
{
    /// <summary>Adds or closes incidents in the context; the caller saves.</summary>
    Task TrackAsync(
        VpnServer server,
        bool wasReachable,
        bool reachable,
        AvailabilityProbeResultDto probe,
        string summary,
        CancellationToken ct);
}

public sealed class AvailabilityIncidentRecorder(
    ApplicationDbContext db,
    IAvailabilityControlProbe controlProbe) : IAvailabilityIncidentRecorder
{
    public async Task TrackAsync(
        VpnServer server,
        bool wasReachable,
        bool reachable,
        AvailabilityProbeResultDto probe,
        string summary,
        CancellationToken ct)
    {
        var open = await db.AvailabilityIncidents
            .Where(i => i.VpnServerId == server.Id && i.RecoveredAtUtc == null)
            .ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;

        if (reachable)
        {
            foreach (var incident in open)
            {
                incident.RecoveredAtUtc = now;
                incident.LastUpdate = now;
            }

            return;
        }

        // Only the first failure is recorded: that is the moment the cause can still be seen.
        if (!wasReachable || open.Count > 0)
            return;

        var apiUrl = (server.ApiUrl ?? string.Empty).Trim();
        var control = await controlProbe.CheckAsync(apiUrl, ct);
        db.AvailabilityIncidents.Add(new AvailabilityIncident
        {
            VpnServerId = server.Id,
            ApiUrl = apiUrl,
            StartedAtUtc = now,
            Cause = ResolveCause(probe, apiUrl),
            Verdict = ResolveVerdict(control),
            Summary = summary,
            ProbeResultJson = ProjectJson.Serialize(probe),
            ControlResultJson = ProjectJson.Serialize(control),
            CreateDate = now,
            LastUpdate = now,
        });
    }

    internal static string ResolveCause(AvailabilityProbeResultDto probe, string apiUrl)
    {
        if (probe.Dns is { Ok: false })
            return AvailabilityIncidentCause.Dns;

        var port = Uri.TryCreate(apiUrl, UriKind.Absolute, out var uri) ? uri.Port : 0;
        if (probe.Ports.Any(p => p.Port == port && !p.Ok))
            return AvailabilityIncidentCause.Tcp;

        return probe.Http is null ? AvailabilityIncidentCause.Unknown : AvailabilityIncidentCause.Http;
    }

    internal static string ResolveVerdict(AvailabilityControlResult control) => control switch
    {
        { HttpOk: true } => AvailabilityIncidentVerdict.BlockedForProbe,
        { DnsOk: false } => AvailabilityIncidentVerdict.DnsMissing,
        { TcpOk: false } or { HttpOk: false } => AvailabilityIncidentVerdict.ServerDown,
        _ => AvailabilityIncidentVerdict.Unknown,
    };
}
