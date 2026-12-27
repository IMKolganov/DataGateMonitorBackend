namespace DataGateMonitor.SharedModels.ClientDiagnostics;

/// <summary>Filters shared by all admin analytics endpoints (query-string bound).</summary>
public sealed class ClientDiagnosticQuery
{
    /// <summary>Inclusive start (UTC). Default: ToUtc minus 7 days.</summary>
    public DateTimeOffset? FromUtc { get; set; }
    /// <summary>Exclusive end (UTC). Default: now.</summary>
    public DateTimeOffset? ToUtc { get; set; }
    public string? Platform { get; set; }
    public string? ClientVersion { get; set; }
    public string? OsVersion { get; set; }
    public int? ServerId { get; set; }
    public string? Protocol { get; set; }
    public string? Transport { get; set; }
    public string? NetworkType { get; set; }
    public string? Country { get; set; }
    public int? Asn { get; set; }
    public string? EventType { get; set; }
    public string? FailureReason { get; set; }
    public string? Severity { get; set; }
    /// <summary>true = only reports with Recovered=true, false = Recovered=false.</summary>
    public bool? Recovered { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
    /// <summary>Time series bucket: "hour" or "day".</summary>
    public string? Bucket { get; set; }
}
