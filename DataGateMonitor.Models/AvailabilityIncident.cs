namespace DataGateMonitor.Models;

/// <summary>
/// One outage seen by the external availability probe: opened on the first failed check of a server,
/// closed when the probe reaches it again. Keeps what both vantage points saw at that moment.
/// </summary>
public class AvailabilityIncident : BaseEntity<int>
{
    public int VpnServerId { get; set; }
    public string ApiUrl { get; set; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? RecoveredAtUtc { get; set; }

    /// <summary>Step that failed for the external probe. See <see cref="AvailabilityIncidentCause"/>.</summary>
    public string Cause { get; set; } = AvailabilityIncidentCause.Unknown;

    /// <summary>Comparison with the control check. See <see cref="AvailabilityIncidentVerdict"/>.</summary>
    public string Verdict { get; set; } = AvailabilityIncidentVerdict.Unknown;

    public string Summary { get; set; } = string.Empty;
    public string? ProbeResultJson { get; set; }
    public string? ControlResultJson { get; set; }
}

public static class AvailabilityIncidentCause
{
    public const string Dns = "dns";
    public const string Tcp = "tcp";
    public const string Http = "http";
    public const string Unknown = "unknown";
}

public static class AvailabilityIncidentVerdict
{
    /// <summary>The external probe cannot reach the server, the backend can.</summary>
    public const string BlockedForProbe = "blocked_for_probe";
    /// <summary>Neither can reach it.</summary>
    public const string ServerDown = "server_down";
    /// <summary>The name does not resolve for the backend either.</summary>
    public const string DnsMissing = "dns_missing";
    public const string Unknown = "unknown";
}
