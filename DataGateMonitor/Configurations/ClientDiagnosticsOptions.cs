using DataGateMonitor.SharedModels.ClientDiagnostics;

namespace DataGateMonitor.Configurations;

/// <summary>
/// Section <c>ClientDiagnostics</c> (env: <c>ClientDiagnostics__Enabled=true</c>, <c>ClientDiagnostics__Policy__AutomaticFailoverEnabled=true</c>, ...).
/// Independent from <see cref="CrashIngestOptions"/>. <see cref="Enabled"/> defaults to false, so the backend ships inert.
/// Invalid values never stop the host: <see cref="Normalize"/> clamps them and reports what it changed.
/// </summary>
public sealed class ClientDiagnosticsOptions
{
    public const string SectionName = "ClientDiagnostics";

    /// <summary>Master switch for POST ingest/batch. When false they answer Status=Disabled and store nothing.</summary>
    public bool Enabled { get; set; }
    /// <summary>Accept reports about successful connections (ConnectionEstablished, ...).</summary>
    public bool ConnectionReportsEnabled { get; set; } = true;
    /// <summary>Accept failure reports.</summary>
    public bool FailureReportsEnabled { get; set; } = true;
    public bool RequireHttps { get; set; } = true;

    public int MaxBatchReports { get; set; } = 50;
    public int MaxReportBytes { get; set; } = 32 * 1024;
    public int MaxRequestBytes { get; set; } = 512 * 1024;
    public int MaxTimelineEntries { get; set; } = 50;

    /// <summary>Reports older than this are rejected (TooOld): they would be deleted by retention anyway.</summary>
    public int MaxReportAgeDays { get; set; } = 30;
    public int MaxFutureSkewMinutes { get; set; } = 10;

    public int AnonymousRateLimitRequests { get; set; } = 300;
    public int AuthenticatedRateLimitRequests { get; set; } = 120;
    public int RateLimitWindowSeconds { get; set; } = 60;
    /// <summary>Retry-After sent with 503 (storage failure) and with Status=RetryLater.</summary>
    public int StorageRetryAfterSeconds { get; set; } = 120;

    public int AdminMaxRangeDays { get; set; } = 31;
    public int AdminMaxPageSize { get; set; } = 200;

    public ClientDiagnosticsPolicyOptions Policy { get; set; } = new();
    public ClientDiagnosticsRetentionOptions Retention { get; set; } = new();
    public ClientDiagnosticsAvailabilityOptions Availability { get; set; } = new();
    public ClientDiagnosticsNetworkOptions Network { get; set; } = new();

    /// <summary>Per-platform rollout overrides, keyed by platform name (Android, Windows, macOS, iOS, Linux; case-insensitive).</summary>
    public Dictionary<string, ClientDiagnosticsPlatformOptions> Platforms { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Clamps every value into its documented range. Returns one message per corrected value (for a single startup warning and tests).</summary>
    public IReadOnlyList<string> Normalize()
    {
        var changes = new List<string>();
        MaxBatchReports = Clamp(MaxBatchReports, 1, 50, nameof(MaxBatchReports), changes);
        MaxReportBytes = Clamp(MaxReportBytes, 1024, 32 * 1024, nameof(MaxReportBytes), changes);
        MaxRequestBytes = Clamp(MaxRequestBytes, 1024, 512 * 1024, nameof(MaxRequestBytes), changes);
        MaxTimelineEntries = Clamp(MaxTimelineEntries, 0, 50, nameof(MaxTimelineEntries), changes);
        MaxReportAgeDays = Clamp(MaxReportAgeDays, 1, 365, nameof(MaxReportAgeDays), changes);
        MaxFutureSkewMinutes = Clamp(MaxFutureSkewMinutes, 0, 120, nameof(MaxFutureSkewMinutes), changes);
        AnonymousRateLimitRequests = Clamp(AnonymousRateLimitRequests, 1, 10_000, nameof(AnonymousRateLimitRequests), changes);
        AuthenticatedRateLimitRequests = Clamp(AuthenticatedRateLimitRequests, 1, 10_000, nameof(AuthenticatedRateLimitRequests), changes);
        RateLimitWindowSeconds = Clamp(RateLimitWindowSeconds, 1, 3600, nameof(RateLimitWindowSeconds), changes);
        StorageRetryAfterSeconds = Clamp(StorageRetryAfterSeconds, 1, ClientDiagnosticLimits.MaxRetryAfterSeconds, nameof(StorageRetryAfterSeconds), changes);
        AdminMaxRangeDays = Clamp(AdminMaxRangeDays, 1, 366, nameof(AdminMaxRangeDays), changes);
        AdminMaxPageSize = Clamp(AdminMaxPageSize, 1, 1000, nameof(AdminMaxPageSize), changes);
        Policy ??= new();
        Retention ??= new();
        Availability ??= new();
        Network ??= new();
        Platforms ??= new(StringComparer.OrdinalIgnoreCase);
        Policy.Normalize(changes);
        Retention.Normalize(changes);
        Availability.Normalize(changes);
        Network.Normalize(changes);
        return changes;
    }

    internal static int Clamp(int value, int min, int max, string name, List<string> changes)
    {
        var clamped = Math.Min(max, Math.Max(min, value));
        if (clamped != value)
            changes.Add($"{name}={value} is outside [{min},{max}], using {clamped}.");
        return clamped;
    }

    internal static double Clamp(double value, double min, double max, string name, List<string> changes)
    {
        var clamped = double.IsNaN(value) ? min : Math.Min(max, Math.Max(min, value));
        if (clamped != value)
            changes.Add($"{name}={value} is outside [{min},{max}], using {clamped}.");
        return clamped;
    }
}

public sealed class ClientDiagnosticsPolicyOptions
{
    public int PolicyVersion { get; set; } = 1;
    /// <summary>Automatic failover is OFF by default and only ever a hint to clients; the backend never switches servers.</summary>
    public bool AutomaticFailoverEnabled { get; set; }
    public bool ManualSelectionFailoverEnabled { get; set; }
    public int SameServerRetryCount { get; set; } = 2;
    public int TransportTimeoutMs { get; set; } = 5000;
    public int VpnHandshakeTimeoutMs { get; set; } = 15000;
    public int MaxAlternativeServers { get; set; } = 3;
    public int ServerCooldownSeconds { get; set; } = 600;
    public int MaxRecoveryDurationSeconds { get; set; } = 60;
    public int InitialRecoveryDelaySeconds { get; set; } = 120;
    public int MaxRecoveryDelaySeconds { get; set; } = 900;
    public int RetryJitterPercent { get; set; } = 20;
    public int PolicyCacheSeconds { get; set; } = 3600;
    /// <summary>Fraction (0..1) of successful sessions clients should report.</summary>
    public double SuccessfulSessionSampleRate { get; set; } = 1.0;

    internal void Normalize(List<string> changes)
    {
        PolicyVersion = ClientDiagnosticsOptions.Clamp(PolicyVersion, 1, int.MaxValue, "Policy.PolicyVersion", changes);
        SameServerRetryCount = ClientDiagnosticsOptions.Clamp(SameServerRetryCount, 0, 10, "Policy.SameServerRetryCount", changes);
        TransportTimeoutMs = ClientDiagnosticsOptions.Clamp(TransportTimeoutMs, 500, 60_000, "Policy.TransportTimeoutMs", changes);
        VpnHandshakeTimeoutMs = ClientDiagnosticsOptions.Clamp(VpnHandshakeTimeoutMs, 1000, 120_000, "Policy.VpnHandshakeTimeoutMs", changes);
        MaxAlternativeServers = ClientDiagnosticsOptions.Clamp(MaxAlternativeServers, 0, 10, "Policy.MaxAlternativeServers", changes);
        ServerCooldownSeconds = ClientDiagnosticsOptions.Clamp(ServerCooldownSeconds, 0, 86_400, "Policy.ServerCooldownSeconds", changes);
        MaxRecoveryDurationSeconds = ClientDiagnosticsOptions.Clamp(MaxRecoveryDurationSeconds, 5, 600, "Policy.MaxRecoveryDurationSeconds", changes);
        InitialRecoveryDelaySeconds = ClientDiagnosticsOptions.Clamp(InitialRecoveryDelaySeconds, 1, 3600, "Policy.InitialRecoveryDelaySeconds", changes);
        MaxRecoveryDelaySeconds = ClientDiagnosticsOptions.Clamp(MaxRecoveryDelaySeconds, InitialRecoveryDelaySeconds, 86_400, "Policy.MaxRecoveryDelaySeconds", changes);
        RetryJitterPercent = ClientDiagnosticsOptions.Clamp(RetryJitterPercent, 0, 100, "Policy.RetryJitterPercent", changes);
        PolicyCacheSeconds = ClientDiagnosticsOptions.Clamp(PolicyCacheSeconds, 60, 86_400, "Policy.PolicyCacheSeconds", changes);
        SuccessfulSessionSampleRate = ClientDiagnosticsOptions.Clamp(SuccessfulSessionSampleRate, 0.0, 1.0, "Policy.SuccessfulSessionSampleRate", changes);
    }
}

public sealed class ClientDiagnosticsRetentionOptions
{
    /// <summary>Independent switch: false = never delete anything.</summary>
    public bool CleanupEnabled { get; set; } = true;
    public int ReportRetentionDays { get; set; } = 30;
    public int AttemptRetentionDays { get; set; } = 30;
    public int BatchSize { get; set; } = 1000;
    public int MaxBatchesPerRun { get; set; } = 50;
    public int RunIntervalMinutes { get; set; } = 60;
    public int PauseBetweenBatchesMs { get; set; } = 200;

    internal void Normalize(List<string> changes)
    {
        ReportRetentionDays = ClientDiagnosticsOptions.Clamp(ReportRetentionDays, 1, 3650, "Retention.ReportRetentionDays", changes);
        AttemptRetentionDays = ClientDiagnosticsOptions.Clamp(AttemptRetentionDays, 1, 3650, "Retention.AttemptRetentionDays", changes);
        BatchSize = ClientDiagnosticsOptions.Clamp(BatchSize, 10, 10_000, "Retention.BatchSize", changes);
        MaxBatchesPerRun = ClientDiagnosticsOptions.Clamp(MaxBatchesPerRun, 1, 10_000, "Retention.MaxBatchesPerRun", changes);
        RunIntervalMinutes = ClientDiagnosticsOptions.Clamp(RunIntervalMinutes, 1, 1440, "Retention.RunIntervalMinutes", changes);
        PauseBetweenBatchesMs = ClientDiagnosticsOptions.Clamp(PauseBetweenBatchesMs, 0, 10_000, "Retention.PauseBetweenBatchesMs", changes);
    }
}

public sealed class ClientDiagnosticsAvailabilityOptions
{
    public int MinAttempts { get; set; } = 20;
    public int MinInstallations { get; set; } = 5;
    public double DegradedFailureRate { get; set; } = 0.25;
    public double UnavailableFailureRate { get; set; } = 0.80;
    /// <summary>Share of failures that must come from one ASN/country to suggest a provider/regional restriction.</summary>
    public double ConcentrationShare { get; set; } = 0.80;
    /// <summary>A restriction hypothesis also needs successful reports from other ASNs/countries or alternatives to contrast against.</summary>
    public int MinContrastingInstallations { get; set; } = 3;
    /// <summary>
    /// Provider (ASN) restriction hypotheses are OFF by default: the ASN comes from the upload address, which is not necessarily
    /// the network where the failure happened. Enable only after validating the ASN data in your deployment.
    /// </summary>
    public bool ProviderRestrictionEnabled { get; set; }
    /// <summary>A probe result older than this is stale and ignored for classification (still shown, flagged stale).</summary>
    public int ProbeStaleAfterMinutes { get; set; } = 60;
    /// <summary>The RF probe counts as "unavailable during the range" when it was unavailable for at least this share of the observed time.</summary>
    public double HistoricalUnavailableShare { get; set; } = 0.5;
    /// <summary>Record server-state snapshots (diagnostics-owned table) so that historical ranges can be judged. Runs only while diagnostics are enabled.</summary>
    public bool SnapshotEnabled { get; set; } = true;
    public int SnapshotIntervalMinutes { get; set; } = 5;
    /// <summary>An unchanged server is re-recorded at least this often, so coverage gaps (service down) are distinguishable from stable state.</summary>
    public int SnapshotHeartbeatHours { get; set; } = 6;
    /// <summary>If a range ends within this many minutes of now and no history exists, a fresh current probe may be used (marked CurrentFallback).</summary>
    public int CurrentFallbackWindowMinutes { get; set; } = 15;
    /// <summary>Minimum share (0..1) of the requested range that stored snapshots must cover before they are used as evidence; below it the evidence is Unknown.</summary>
    public double MinHistoryCoverage { get; set; } = 0.5;

    internal void Normalize(List<string> changes)
    {
        ProbeStaleAfterMinutes = ClientDiagnosticsOptions.Clamp(ProbeStaleAfterMinutes, 1, 10_080, "Availability.ProbeStaleAfterMinutes", changes);
        HistoricalUnavailableShare = ClientDiagnosticsOptions.Clamp(HistoricalUnavailableShare, 0.05, 1.0, "Availability.HistoricalUnavailableShare", changes);
        SnapshotIntervalMinutes = ClientDiagnosticsOptions.Clamp(SnapshotIntervalMinutes, 1, 1440, "Availability.SnapshotIntervalMinutes", changes);
        SnapshotHeartbeatHours = ClientDiagnosticsOptions.Clamp(SnapshotHeartbeatHours, 1, 168, "Availability.SnapshotHeartbeatHours", changes);
        MinHistoryCoverage = ClientDiagnosticsOptions.Clamp(MinHistoryCoverage, 0.0, 1.0, "Availability.MinHistoryCoverage", changes);
        CurrentFallbackWindowMinutes = ClientDiagnosticsOptions.Clamp(CurrentFallbackWindowMinutes, 0, 1440, "Availability.CurrentFallbackWindowMinutes", changes);
        MinAttempts = ClientDiagnosticsOptions.Clamp(MinAttempts, 1, 1_000_000, "Availability.MinAttempts", changes);
        MinInstallations = ClientDiagnosticsOptions.Clamp(MinInstallations, 2, 100_000, "Availability.MinInstallations", changes);
        DegradedFailureRate = ClientDiagnosticsOptions.Clamp(DegradedFailureRate, 0.01, 1.0, "Availability.DegradedFailureRate", changes);
        UnavailableFailureRate = ClientDiagnosticsOptions.Clamp(UnavailableFailureRate, DegradedFailureRate, 1.0, "Availability.UnavailableFailureRate", changes);
        ConcentrationShare = ClientDiagnosticsOptions.Clamp(ConcentrationShare, 0.5, 1.0, "Availability.ConcentrationShare", changes);
        MinContrastingInstallations = ClientDiagnosticsOptions.Clamp(MinContrastingInstallations, 1, 100_000, "Availability.MinContrastingInstallations", changes);
    }
}

public sealed class ClientDiagnosticsNetworkOptions
{
    /// <summary>
    /// Optional path to a MaxMind GeoLite2-ASN (or GeoIP2-ISP compatible) .mmdb that YOU supply. Nothing is downloaded or redistributed
    /// by this feature. null/missing/unreadable = ASN stays null; ingestion is never affected.
    /// </summary>
    public string? AsnDatabasePath { get; set; }
    /// <summary>
    /// Reports uploaded later than this after they occurred (offline queue) are not attributed: the upload address is probably not
    /// the network the event happened on.
    /// </summary>
    public int MaxAttributionDelayMinutes { get; set; } = 5;

    internal void Normalize(List<string> changes)
    {
        MaxAttributionDelayMinutes = ClientDiagnosticsOptions.Clamp(MaxAttributionDelayMinutes, 0, 1440, "Network.MaxAttributionDelayMinutes", changes);
    }
}

public sealed class ClientDiagnosticsPlatformOptions
{
    /// <summary>null = inherit global. false = diagnostics and failover hints off for this platform.</summary>
    public bool? Enabled { get; set; }
    public bool? AutomaticFailoverEnabled { get; set; }
    public bool? ManualSelectionFailoverEnabled { get; set; }
    /// <summary>Clients older than this get diagnostics/failover switched off by the policy. Dotted numeric compare (e.g. "1.0.13").</summary>
    public string? MinClientVersion { get; set; }
}
