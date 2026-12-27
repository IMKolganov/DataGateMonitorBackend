using System.ComponentModel.DataAnnotations;

namespace DataGateMonitor.Models;

/// <summary>
/// One client-reported diagnostic event. Deliberately not a <see cref="BaseEntity{TKey}"/> (no CreateDate/LastUpdate
/// churn: <see cref="ReceivedAtUtc"/> is the only server timestamp) and deliberately without foreign keys to
/// VpnServers/Users, so history survives server deletion and user merges.
/// </summary>
public class ClientDiagnosticReport
{
    [Key]
    public long Id { get; set; }

    /// <summary>Client-generated idempotency key (unique).</summary>
    public Guid ReportId { get; set; }

    public Guid? ConnectionSessionId { get; set; }
    public Guid? AttemptId { get; set; }
    public int? SequenceNumber { get; set; }

    /// <summary>Optional pseudonymous, resettable, application-generated id.</summary>
    [MaxLength(64)]
    public string? InstallationId { get; set; }

    /// <summary>From validated JWT claims only; never from the request body. No FK.</summary>
    public int? UserId { get; set; }

    /// <summary>No FK on purpose.</summary>
    public int? ServerId { get; set; }

    [MaxLength(32)] public string Platform { get; set; } = null!;
    [MaxLength(32)] public string ClientVersion { get; set; } = null!;
    [MaxLength(32)] public string? BuildNumber { get; set; }
    [MaxLength(64)] public string? OsVersion { get; set; }
    [MaxLength(32)] public string? Architecture { get; set; }
    [MaxLength(64)] public string? DeviceModel { get; set; }
    [MaxLength(64)] public string? EngineVersion { get; set; }

    [MaxLength(32)] public string? Protocol { get; set; }
    [MaxLength(32)] public string? Transport { get; set; }
    [MaxLength(32)] public string? SelectionMode { get; set; }

    [MaxLength(48)] public string EventType { get; set; } = null!;
    [MaxLength(16)] public string Severity { get; set; } = null!;
    [MaxLength(48)] public string? FailureStage { get; set; }
    [MaxLength(48)] public string? FailureReason { get; set; }
    public int? NativeErrorCode { get; set; }
    public bool? UserInitiated { get; set; }

    [MaxLength(24)] public string? NetworkType { get; set; }
    public bool? InternetAvailable { get; set; }
    public bool? BackendAvailable { get; set; }
    public bool? NetworkChanged { get; set; }

    /// <summary>ISO-3166 alpha-2. Derived from the upload address only when it is not a VPN exit; see attribution source.</summary>
    [MaxLength(2)] public string? CountryCode { get; set; }
    public int? Asn { get; set; }
    [MaxLength(32)] public string? NetworkAttributionSource { get; set; }
    [MaxLength(16)] public string? NetworkAttributionConfidence { get; set; }

    public bool? Recovered { get; set; }
    public int? SameServerAttempts { get; set; }
    public int? AlternativeServerAttempts { get; set; }
    public int? OriginalServerId { get; set; }
    public int? NewServerId { get; set; }
    public long? RecoveryDurationMs { get; set; }
    public long? ConnectedDurationMs { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; }
    public short SchemaVersion { get; set; }

    /// <summary>Bounded jsonb: typed timeline + ipv4/ipv6 flags. Allowlisted fields only, never raw request text.</summary>
    public string? Details { get; set; }

    public List<ClientConnectionAttempt> Attempts { get; set; } = [];
}

public class ClientConnectionAttempt
{
    [Key]
    public long Id { get; set; }

    /// <summary>Owning report. FK with cascade inside the diagnostics tables only.</summary>
    public long ReportRowId { get; set; }
    public ClientDiagnosticReport? Report { get; set; }

    public Guid? AttemptId { get; set; }
    public Guid? ConnectionSessionId { get; set; }
    public short Ordinal { get; set; }

    /// <summary>No FK on purpose.</summary>
    public int? ServerId { get; set; }

    [MaxLength(32)] public string? Protocol { get; set; }
    [MaxLength(32)] public string? Transport { get; set; }
    [MaxLength(48)] public string? Stage { get; set; }
    [MaxLength(16)] public string Result { get; set; } = null!;
    [MaxLength(48)] public string? Reason { get; set; }
    public long? DurationMs { get; set; }

    /// <summary>Copy of the report's times so retention and filters never need a join.</summary>
    public DateTimeOffset OccurredAtUtc { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; }
}

/// <summary>
/// Diagnostics-owned history of what the existing server monitoring said about a server at a point in time.
/// Written (change-only plus a slow heartbeat) by the diagnostics snapshot service from the VpnServers columns; the
/// existing monitoring code is not changed. Without these rows the past state of a server is unknown.
/// </summary>
public class ClientDiagnosticServerAvailabilitySnapshot
{
    [Key]
    public long Id { get; set; }
    public int VpnServerId { get; set; }
    public DateTimeOffset ObservedAtUtc { get; set; }
    public bool IsOnline { get; set; }
    /// <summary>VpnServers.IsAvailabilityCheckEnabled: when false the probe value is meaningless.</summary>
    public bool MonitoringEnabled { get; set; }
    public bool ProbeAvailable { get; set; }
    /// <summary>When the probe last produced the value above (VpnServers.ExternalProbeCheckedAtUtc).</summary>
    public DateTimeOffset? ProbeCheckedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
}
