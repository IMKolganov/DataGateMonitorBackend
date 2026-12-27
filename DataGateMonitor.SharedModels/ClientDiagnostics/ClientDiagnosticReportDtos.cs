namespace DataGateMonitor.SharedModels.ClientDiagnostics;

/// <summary>
/// One diagnostic event. Required: schemaVersion, reportId, occurredAtUtc, eventType, client.platform, client.version.
/// Everything else is optional. Unknown JSON properties are ignored by the backend and never stored.
/// </summary>
public sealed class ClientDiagnosticReportRequest
{
    /// <summary>Required. Currently 1.</summary>
    public int SchemaVersion { get; set; }

    /// <summary>Required. Client-generated UUID, the idempotency key. Reuse it verbatim on every retry.</summary>
    public Guid ReportId { get; set; }

    /// <summary>Optional. One logical connection session (user pressed Connect until final outcome). Not required for startup/server-list events.</summary>
    public Guid? ConnectionSessionId { get; set; }

    /// <summary>Optional. The connection attempt this event belongs to.</summary>
    public Guid? AttemptId { get; set; }

    /// <summary>Optional. Monotonic number inside <see cref="ConnectionSessionId"/> (starts at 1). Used to order events delivered out of order.</summary>
    public int? SequenceNumber { get; set; }

    /// <summary>Optional. Random resettable application-generated id (UUID string, max 64 chars). Never a hardware or advertising id.</summary>
    public string? InstallationId { get; set; }

    /// <summary>Required. UTC instant the event happened on the device (ISO-8601, must end in Z or carry an offset).</summary>
    public DateTimeOffset OccurredAtUtc { get; set; }

    /// <summary>Required. See ClientDiagnosticWire.EventTypes. Unknown values are accepted.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Optional, default "Info".</summary>
    public string? Severity { get; set; }

    public ClientEnvironmentDto Client { get; set; } = new();
    public ClientNetworkDto? Network { get; set; }
    public ClientConnectionDto? Connection { get; set; }
    public ClientFailureDto? Failure { get; set; }
    public ConnectionRecoveryDto? Recovery { get; set; }

    /// <summary>Optional. Per-server attempts summarised in this report (max 20). Each attempt appears once per attemptId even if re-reported.</summary>
    public List<ConnectionAttemptDto>? Attempts { get; set; }

    /// <summary>Optional. Compact ordered event list (max 50). Only typed fields: no free text.</summary>
    public List<ConnectionTimelineEventDto>? Timeline { get; set; }
}

public sealed class ClientEnvironmentDto
{
    /// <summary>Required: Android, Windows, macOS, iOS, Linux (case-insensitive). Other values are accepted as-is.</summary>
    public string Platform { get; set; } = string.Empty;
    /// <summary>Required. App version, e.g. "1.0.13" (max 32).</summary>
    public string Version { get; set; } = string.Empty;
    public string? BuildNumber { get; set; }
    public string? OsVersion { get; set; }
    public string? Architecture { get; set; }
    public string? DeviceModel { get; set; }
    public string? EngineVersion { get; set; }
}

public sealed class ClientNetworkDto
{
    /// <summary>Unknown, WiFi, Cellular, Ethernet, VPN, Other, None.</summary>
    public string? Type { get; set; }
    public bool? InternetAvailable { get; set; }
    public bool? BackendAvailable { get; set; }
    public bool? NetworkChanged { get; set; }
    public bool? Ipv4Available { get; set; }
    public bool? Ipv6Available { get; set; }
    /// <summary>
    /// Set true when the report is (or may be) uploaded through the DataGate VPN itself. The backend then does not derive
    /// country/ASN from the upload address, because it would be the VPN exit and not the network where the failure happened.
    /// </summary>
    public bool? UploadedThroughVpn { get; set; }
}

public sealed class ClientConnectionDto
{
    /// <summary>Backend VpnServer id. Optional: unknown before a server is selected. May refer to a server that no longer exists.</summary>
    public int? ServerId { get; set; }
    /// <summary>OpenVPN, Xray, Other.</summary>
    public string? Protocol { get; set; }
    /// <summary>UDP, TCP, WSS, Other.</summary>
    public string? Transport { get; set; }
    /// <summary>Automatic, Manual, Imported.</summary>
    public string? SelectionMode { get; set; }
    /// <summary>How long the tunnel had been up when the event happened.</summary>
    public long? ConnectedDurationMs { get; set; }
}

public sealed class ClientFailureDto
{
    /// <summary>See ClientDiagnosticWire.FailureStages.</summary>
    public string? Stage { get; set; }
    /// <summary>See ClientDiagnosticWire.FailureReasons.</summary>
    public string? Reason { get; set; }
    /// <summary>Platform/engine numeric error code, e.g. errno 104. Not a message.</summary>
    public int? NativeErrorCode { get; set; }
    /// <summary>true when the user caused it (cancel, disconnect). Such events are never infrastructure failures.</summary>
    public bool? UserInitiated { get; set; }
}

public sealed class ConnectionRecoveryDto
{
    public int? SameServerAttempts { get; set; }
    public int? AlternativeServerAttempts { get; set; }
    public bool? Recovered { get; set; }
    public int? OriginalServerId { get; set; }
    public int? NewServerId { get; set; }
    public long? DurationMs { get; set; }
}

public sealed class ConnectionAttemptDto
{
    /// <summary>Optional but recommended: lets the backend count a re-reported attempt once.</summary>
    public Guid? AttemptId { get; set; }
    public int? ServerId { get; set; }
    public string? Protocol { get; set; }
    public string? Transport { get; set; }
    /// <summary>Stage reached / failed at. See FailureStages.</summary>
    public string? Stage { get; set; }
    /// <summary>Succeeded, Failed, Cancelled, Skipped.</summary>
    public string Result { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public long? DurationMs { get; set; }
}

public sealed class ConnectionTimelineEventDto
{
    /// <summary>Milliseconds since the first timeline entry (or session start). 0..86400000.</summary>
    public long OffsetMs { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string? Stage { get; set; }
    public string? Reason { get; set; }
    public int? ServerId { get; set; }
}
