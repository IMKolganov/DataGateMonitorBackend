namespace DataGateMonitor.SharedModels.DataGateMonitor.AvailabilityCheck.Dto;

/// <summary>One server outage with what was seen at its first failed check.</summary>
public sealed class AvailabilityIncidentDto
{
    public int Id { get; set; }

    public int VpnServerId { get; set; }

    public string ServerName { get; set; } = string.Empty;

    public string ApiUrl { get; set; } = string.Empty;

    public DateTimeOffset ServerCreatedAtUtc { get; set; }

    public bool IsServerDeleted { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; }

    public DateTimeOffset? RecoveredAtUtc { get; set; }

    /// <summary>Hours from the creation of the server to this outage.</summary>
    public double ServerAgeHours { get; set; }

    /// <summary><c>dns</c>, <c>tcp</c>, <c>http</c> or <c>unknown</c>.</summary>
    public string Cause { get; set; } = string.Empty;

    /// <summary><c>blocked_for_probe</c>, <c>server_down</c>, <c>dns_missing</c> or <c>unknown</c>.</summary>
    public string Verdict { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;
}
