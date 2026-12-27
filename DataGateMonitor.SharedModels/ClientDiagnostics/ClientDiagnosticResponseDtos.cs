namespace DataGateMonitor.SharedModels.ClientDiagnostics;

public sealed class ClientDiagnosticBatchRequest
{
    public int SchemaVersion { get; set; }
    /// <summary>1..50 reports.</summary>
    public List<ClientDiagnosticReportRequest> Reports { get; set; } = [];
}

public sealed class ClientDiagnosticIngestResponse
{
    public Guid? ReportId { get; set; }
    /// <summary>Accepted, Duplicate, Rejected, RetryLater, Disabled.</summary>
    public string Status { get; set; } = string.Empty;
    /// <summary>Set when Status is Rejected (see ClientDiagnosticWire.RejectCodes).</summary>
    public string? Code { get; set; }
    public string? Message { get; set; }
    /// <summary>Set when Status is RetryLater.</summary>
    public int? RetryAfterSeconds { get; set; }
}

public sealed class ClientDiagnosticBatchResponse
{
    public int Accepted { get; set; }
    public int Duplicates { get; set; }
    public int Rejected { get; set; }
    public int RetryLater { get; set; }
    /// <summary>true when the server has diagnostics ingestion switched off: nothing was processed, Results is empty, do not retry.</summary>
    public bool Disabled { get; set; }
    /// <summary>One entry per submitted report, same order. Entries of unparsable reports have a null ReportId.</summary>
    public List<ClientDiagnosticIngestResponse> Results { get; set; } = [];
}

public sealed class ClientDiagnosticPolicyResponse
{
    public int SchemaVersion { get; set; } = 1;
    public int PolicyVersion { get; set; } = 1;
    public bool DiagnosticsEnabled { get; set; }
    public bool ConnectionReportsEnabled { get; set; }
    public bool FailureReportsEnabled { get; set; }
    public bool AutomaticFailoverEnabled { get; set; }
    public bool ManualSelectionFailoverEnabled { get; set; }
    public int SameServerRetryCount { get; set; }
    public int TransportTimeoutMs { get; set; }
    public int VpnHandshakeTimeoutMs { get; set; }
    public int MaxAlternativeServers { get; set; }
    public int ServerCooldownSeconds { get; set; }
    public int MaxRecoveryDurationSeconds { get; set; }
    public int InitialRecoveryDelaySeconds { get; set; }
    public int MaxRecoveryDelaySeconds { get; set; }
    public int RetryJitterPercent { get; set; }
    public int PolicyCacheSeconds { get; set; }
    public double SuccessfulSessionSampleRate { get; set; }
    public int MaxBatchReports { get; set; } = ClientDiagnosticLimits.MaxBatchReports;
    public int MaxReportBytes { get; set; } = ClientDiagnosticLimits.MaxReportBytes;
    /// <summary>Always false. Profiles imported by the user are never replaced automatically, whatever the failover flags say.</summary>
    public bool ImportedProfilesAutoReplacementAllowed { get; set; }
}

// ---------------- Admin DTOs ----------------

public sealed class ClientDiagnosticRatioDto
{
    public long Numerator { get; set; }
    public long Denominator { get; set; }
    /// <summary>Null when the denominator is 0.</summary>
    public double? Rate { get; set; }
    /// <summary>Plain-language definition of numerator and denominator.</summary>
    public string Definition { get; set; } = string.Empty;
}

public sealed class ClientDiagnosticCountDto
{
    public string Key { get; set; } = string.Empty;
    public long Count { get; set; }
}

public sealed class ClientDiagnosticSummaryDto
{
    public DateTimeOffset FromUtc { get; set; }
    public DateTimeOffset ToUtc { get; set; }
    public long TotalReports { get; set; }
    public long DistinctInstallations { get; set; }
    /// <summary>Reports with no ConnectionSessionId (startup, server-list, network events). Not part of any session metric.</summary>
    public long ReportsWithoutSession { get; set; }
    public long LogicalSessions { get; set; }
    public long DistinctAttempts { get; set; }
    /// <summary>Sessions that reached a tunnel.</summary>
    public long EstablishedSessions { get; set; }
    /// <summary>Sessions that ended without a tunnel because of an infrastructure/transport problem.</summary>
    public long FailedSessions { get; set; }
    /// <summary>Sessions rejected by access policy (auth, subscription, quota, access revoked, permission).</summary>
    public long PolicyRejectedSessions { get; set; }
    /// <summary>Sessions ended by the user/app before an outcome.</summary>
    public long CancelledSessions { get; set; }
    /// <summary>Sessions with no terminal outcome yet (not counted as failures).</summary>
    public long IncompleteSessions { get; set; }
    /// <summary>Sessions that had at least one unexpected disconnect (not the number of disconnect events: see UnexpectedDisconnectEvents).</summary>
    public long UnexpectedDisconnections { get; set; }
    public long UserInitiatedDisconnections { get; set; }
    /// <summary>Number of unexpected-disconnect events (ConnectionLost, TunnelUnresponsive). One session can contribute many.</summary>
    public long UnexpectedDisconnectEvents { get; set; }
    /// <summary>Number of ReconnectSucceeded + ReconnectFailed events (reconnect cycles reported).</summary>
    public long ReconnectEvents { get; set; }
    /// <summary>Sessions that recovered at least once (a ReconnectSucceeded or FailoverSucceeded event).</summary>
    public long SessionsRecovered { get; set; }
    /// <summary>Sessions that were ended or interrupted by an access-policy event (quota, subscription, access revoked, ...), even if they connected first.</summary>
    public long SessionsWithPolicyEvent { get; set; }
    /// <summary>Sessions that reached a tunnel after at least one failed attempt or failover (initial failure, later success).</summary>
    public long SessionsEstablishedAfterFailure { get; set; }
    public long AllServersFailedCount { get; set; }
    public long RecoveryBudgetExhaustedCount { get; set; }
    /// <summary>established / (established + failed). Cancelled, policy-rejected and incomplete sessions are excluded.</summary>
    public ClientDiagnosticRatioDto ConnectionSuccessRate { get; set; } = new();
    /// <summary>Attempts with result Succeeded / attempts with result Succeeded or Failed (distinct attemptId).</summary>
    public ClientDiagnosticRatioDto AttemptSuccessRate { get; set; } = new();
    /// <summary>Sessions with a ReconnectSucceeded / sessions with a ReconnectSucceeded or ReconnectFailed.</summary>
    public ClientDiagnosticRatioDto ReconnectSuccessRate { get; set; } = new();
    /// <summary>Sessions with a FailoverSucceeded / sessions with a FailoverSucceeded or FailoverFailed.</summary>
    public ClientDiagnosticRatioDto FailoverSuccessRate { get; set; } = new();
    public double? AvgConnectionEstablishmentMs { get; set; }
    public double? AvgRecoveryDurationMs { get; set; }
    /// <summary>Connected duration of disconnect events (ConnectedDurationMs), when reported.</summary>
    public double? ConnectedDurationP50Ms { get; set; }
    public double? ConnectedDurationP95Ms { get; set; }
    public double? ConnectedDurationP99Ms { get; set; }
    public List<ClientDiagnosticCountDto> TopFailureStages { get; set; } = [];
    public List<ClientDiagnosticCountDto> TopFailureReasons { get; set; } = [];
    /// <summary>Honest-coverage notes: sampling, sample size, legacy-client exclusion.</summary>
    public ClientDiagnosticCoverageDto Coverage { get; set; } = new();
}

public sealed class ClientDiagnosticCoverageDto
{
    /// <summary>Always true: only clients that send diagnostics are in these numbers. Legacy clients are not in any denominator.</summary>
    public bool InstrumentedClientsOnly { get; set; } = true;
    public double SuccessfulSessionSampleRate { get; set; }
    /// <summary>True when sampling &lt; 1: the success side is under-reported and success rates are biased low.</summary>
    public bool SuccessRateMayBeBiased { get; set; }
    public long SampleSize { get; set; }
    public string Note { get; set; } = string.Empty;
}

public sealed class ClientDiagnosticReportDto
{
    public long Id { get; set; }
    public Guid ReportId { get; set; }
    public Guid? ConnectionSessionId { get; set; }
    public Guid? AttemptId { get; set; }
    public int? SequenceNumber { get; set; }
    public string? InstallationId { get; set; }
    public int? UserId { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public string ClientVersion { get; set; } = string.Empty;
    public string? BuildNumber { get; set; }
    public string? OsVersion { get; set; }
    public string? Architecture { get; set; }
    public string? DeviceModel { get; set; }
    public string? EngineVersion { get; set; }
    public string? NetworkType { get; set; }
    public bool? InternetAvailable { get; set; }
    public bool? BackendAvailable { get; set; }
    public string? CountryCode { get; set; }
    public int? Asn { get; set; }
    /// <summary>E.g. "UploadAddressGeoLite" or "None". The upload address may be a VPN exit: low confidence.</summary>
    public string? NetworkAttributionSource { get; set; }
    public string? NetworkAttributionConfidence { get; set; }
    public int? ServerId { get; set; }
    public string? Protocol { get; set; }
    public string? Transport { get; set; }
    public string? SelectionMode { get; set; }
    public long? ConnectedDurationMs { get; set; }
    public string? FailureStage { get; set; }
    public string? FailureReason { get; set; }
    public int? NativeErrorCode { get; set; }
    public bool? UserInitiated { get; set; }
    public bool? Recovered { get; set; }
    public int? SameServerAttempts { get; set; }
    public int? AlternativeServerAttempts { get; set; }
    public int? OriginalServerId { get; set; }
    public int? NewServerId { get; set; }
    public long? RecoveryDurationMs { get; set; }
    public int SchemaVersion { get; set; }
    public List<ConnectionAttemptDto> Attempts { get; set; } = [];
    public List<ConnectionTimelineEventDto> Timeline { get; set; } = [];
}

public sealed class ClientDiagnosticReportListDto
{
    public int Page { get; set; }
    public int PageSize { get; set; }
    public long Total { get; set; }
    public List<ClientDiagnosticReportDto> Items { get; set; } = [];
}

public sealed class ClientDiagnosticSessionDto
{
    public Guid ConnectionSessionId { get; set; }
    public DateTimeOffset? FirstEventUtc { get; set; }
    public DateTimeOffset? LastEventUtc { get; set; }
    public int ReportCount { get; set; }
    /// <summary>Established, Failed, PolicyRejected, Cancelled, Incomplete.</summary>
    public string Outcome { get; set; } = string.Empty;
    public bool Recovered { get; set; }
    public List<int> ServersTried { get; set; } = [];
    /// <summary>Reports ordered by SequenceNumber, then OccurredAtUtc.</summary>
    public List<ClientDiagnosticReportDto> Events { get; set; } = [];
}

public sealed class ClientDiagnosticServerStatsDto
{
    public int ServerId { get; set; }
    /// <summary>Null when the server was deleted: reports still exist.</summary>
    public string? ServerName { get; set; }
    public bool ServerExists { get; set; }
    public long Attempts { get; set; }
    public long Succeeded { get; set; }
    public long Failed { get; set; }
    public double? FailureRate { get; set; }
    public long DistinctInstallations { get; set; }
    public long DistinctAsns { get; set; }
    public long DistinctCountries { get; set; }
    /// <summary>Failed attempts that carry a known ASN / country (the denominators of the shares below; complete counts, not top-N).</summary>
    public long FailuresWithAsn { get; set; }
    public long FailuresWithCountry { get; set; }
    public double? TopFailureAsnShare { get; set; }
    public double? TopFailureCountryShare { get; set; }
    /// <summary>Output-only top lists (at most 10); the totals above are computed over all failures.</summary>
    public List<ClientDiagnosticCountDto> TopFailureAsns { get; set; } = [];
    public List<ClientDiagnosticCountDto> TopFailureCountries { get; set; } = [];
    public long FailoverAwayCount { get; set; }
    public long FailoverSucceededToThisServer { get; set; }
    public List<ClientDiagnosticCountDto> FailureStages { get; set; } = [];
    public List<ClientDiagnosticCountDto> FailureReasons { get; set; } = [];
    public ClientDiagnosticAvailabilityDto Availability { get; set; } = new();
}

public sealed class ClientDiagnosticAvailabilityDto
{
    /// <summary>See ClientDiagnosticWire.AvailabilityCategories. Observational only: nothing is changed automatically.</summary>
    public string Category { get; set; } = string.Empty;
    /// <summary>Low, Medium, High. Never High from anonymous reports alone.</summary>
    public string Confidence { get; set; } = string.Empty;
    /// <summary>Server-side monitoring state DURING the requested range (from stored history), not now. Null = unknown (no reliable history).</summary>
    public bool? ServerReportsOnline { get; set; }
    /// <summary>RF probe result DURING the requested range (from stored history), not now. Null = unknown (no history, monitoring disabled, or stale).</summary>
    public bool? RfProbeReportsAvailable { get; set; }
    /// <summary>What the history behind the two fields above looks like.</summary>
    public ClientDiagnosticHistoricalEvidenceDto HistoricalEvidence { get; set; } = new();
    /// <summary>Current monitoring state. Informational: shown next to, never mixed into, the historical evidence.</summary>
    public ClientDiagnosticCurrentHealthDto CurrentHealth { get; set; } = new();
    public List<string> Evidence { get; set; } = [];
    public string Uncertainty { get; set; } = string.Empty;
}

public sealed class ClientDiagnosticHistoricalEvidenceDto
{
    /// <summary>None (no stored history for the range), SnapshotHistory (stored observations), CurrentFallback (range ends now and the current probe is fresh).</summary>
    public string Source { get; set; } = "None";
    /// <summary>Share (0..1) of the range covered by stored observations.</summary>
    public double Coverage { get; set; }
    public DateTimeOffset? FirstObservationUtc { get; set; }
    public DateTimeOffset? LastObservationUtc { get; set; }
    /// <summary>Share (0..1) of the observed time the server reported itself online. Null when not observed.</summary>
    public double? OnlineShare { get; set; }
    /// <summary>Share (0..1) of the observed (fresh, monitored) time the RF probe could NOT reach the server. Null when not observed.</summary>
    public double? RfProbeUnavailableShare { get; set; }
}

public sealed class ClientDiagnosticCurrentHealthDto
{
    public bool Exists { get; set; }
    public bool? IsOnline { get; set; }
    public bool? RfProbeAvailable { get; set; }
    public bool AvailabilityMonitoringEnabled { get; set; }
    public DateTimeOffset? ProbeCheckedAtUtc { get; set; }
    public long? ProbeAgeSeconds { get; set; }
    /// <summary>True when the last probe is older than the configured staleness limit. Stale probe results are ignored.</summary>
    public bool ProbeIsStale { get; set; }
}

public sealed class ClientDiagnosticServerListDto
{
    public DateTimeOffset FromUtc { get; set; }
    public DateTimeOffset ToUtc { get; set; }
    public List<ClientDiagnosticServerStatsDto> Items { get; set; } = [];
}

public sealed class ClientDiagnosticFailureStatsDto
{
    public DateTimeOffset FromUtc { get; set; }
    public DateTimeOffset ToUtc { get; set; }
    public List<ClientDiagnosticCountDto> ByStage { get; set; } = [];
    public List<ClientDiagnosticCountDto> ByReason { get; set; } = [];
    public List<ClientDiagnosticCountDto> ByNetworkType { get; set; } = [];
    public List<ClientDiagnosticCountDto> ByCountry { get; set; } = [];
    public List<ClientDiagnosticCountDto> ByAsn { get; set; } = [];
    public List<ClientDiagnosticCountDto> ByServer { get; set; } = [];
    /// <summary>Failure events that are not infrastructure faults (cancel, policy), reported separately.</summary>
    public List<ClientDiagnosticCountDto> ExcludedNonInfrastructure { get; set; } = [];
}

public sealed class ClientDiagnosticFailoverStatsDto
{
    public DateTimeOffset FromUtc { get; set; }
    public DateTimeOffset ToUtc { get; set; }
    public long SessionsWithRecoveryActivity { get; set; }
    public ClientDiagnosticRatioDto ReconnectSuccessRate { get; set; } = new();
    public ClientDiagnosticRatioDto FailoverSuccessRate { get; set; } = new();
    public long AllServersFailed { get; set; }
    public long RecoveryBudgetExhausted { get; set; }
    public double? AvgRecoveryDurationMs { get; set; }
    public double? AvgSameServerAttempts { get; set; }
    public double? AvgAlternativeServerAttempts { get; set; }
}

public sealed class ClientDiagnosticVersionStatsDto
{
    public string Platform { get; set; } = string.Empty;
    public string ClientVersion { get; set; } = string.Empty;
    public long Reports { get; set; }
    public long Sessions { get; set; }
    public long EstablishedSessions { get; set; }
    public long FailedSessions { get; set; }
    public double? FailureRate { get; set; }
    public long DistinctInstallations { get; set; }
}

public sealed class ClientDiagnosticVersionListDto
{
    public DateTimeOffset FromUtc { get; set; }
    public DateTimeOffset ToUtc { get; set; }
    public List<ClientDiagnosticVersionStatsDto> Items { get; set; } = [];
}

public sealed class ClientDiagnosticNetworkAvailabilityDto
{
    public DateTimeOffset FromUtc { get; set; }
    public DateTimeOffset ToUtc { get; set; }
    public List<ClientDiagnosticNetworkBucketDto> Items { get; set; } = [];
}

public sealed class ClientDiagnosticNetworkBucketDto
{
    public string NetworkType { get; set; } = string.Empty;
    public string? CountryCode { get; set; }
    public long Reports { get; set; }
    public long Sessions { get; set; }
    public long EstablishedSessions { get; set; }
    public long FailedSessions { get; set; }
    public double? FailureRate { get; set; }
    public long BackendUnreachableReports { get; set; }
    public long InternetUnavailableReports { get; set; }
}

public sealed class ClientDiagnosticTimeSeriesDto
{
    public DateTimeOffset FromUtc { get; set; }
    public DateTimeOffset ToUtc { get; set; }
    /// <summary>Hour or Day.</summary>
    public string Bucket { get; set; } = string.Empty;
    public List<ClientDiagnosticTimeSeriesPointDto> Points { get; set; } = [];
}

public sealed class ClientDiagnosticTimeSeriesPointDto
{
    public DateTimeOffset BucketStartUtc { get; set; }
    public long Reports { get; set; }
    public long Established { get; set; }
    public long Failures { get; set; }
    public long Disconnections { get; set; }
    public long Failovers { get; set; }
}
