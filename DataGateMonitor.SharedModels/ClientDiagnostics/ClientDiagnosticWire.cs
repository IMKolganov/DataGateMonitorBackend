namespace DataGateMonitor.SharedModels.ClientDiagnostics;

/// <summary>
/// Stable wire values of the client diagnostics API. All values are case-sensitive ASCII strings.
/// DTO fields that carry these values are plain strings (not C# enums) on purpose: a client may send a value
/// that this backend version does not know yet; the report is still accepted and the value is kept as-is
/// (it only has to match <see cref="ClientDiagnosticLimits.IdentifierPattern"/>).
/// </summary>
public static class ClientDiagnosticWire
{
    public const int CurrentSchemaVersion = 1;
    public const int MinSchemaVersion = 1;
    public const int MaxSchemaVersion = 1;

    public static class EventTypes
    {
        public const string ApplicationStarted = "ApplicationStarted";
        public const string ApplicationRecoveredAfterUnexpectedExit = "ApplicationRecoveredAfterUnexpectedExit";
        public const string ConnectionRequested = "ConnectionRequested";
        public const string ServerSelectionStarted = "ServerSelectionStarted";
        public const string ServerSelected = "ServerSelected";
        public const string ServerSelectionFailed = "ServerSelectionFailed";
        public const string ConfigurationRequested = "ConfigurationRequested";
        public const string ConfigurationReceived = "ConfigurationReceived";
        public const string ConfigurationFailed = "ConfigurationFailed";
        public const string ConnectionAttemptStarted = "ConnectionAttemptStarted";
        public const string ConnectionAttemptFailed = "ConnectionAttemptFailed";
        public const string ConnectionEstablished = "ConnectionEstablished";
        public const string ConnectionFailed = "ConnectionFailed";
        public const string TunnelEstablished = "TunnelEstablished";
        public const string TunnelUnresponsive = "TunnelUnresponsive";
        public const string TunnelRecovered = "TunnelRecovered";
        public const string ConnectionLost = "ConnectionLost";
        public const string ConnectionRestored = "ConnectionRestored";
        public const string ReconnectStarted = "ReconnectStarted";
        public const string ReconnectSucceeded = "ReconnectSucceeded";
        public const string ReconnectFailed = "ReconnectFailed";
        public const string FailoverStarted = "FailoverStarted";
        public const string FailoverSucceeded = "FailoverSucceeded";
        public const string FailoverFailed = "FailoverFailed";
        public const string AllServersFailed = "AllServersFailed";
        public const string NoEligibleServers = "NoEligibleServers";
        public const string RecoveryBudgetExhausted = "RecoveryBudgetExhausted";
        public const string NetworkLost = "NetworkLost";
        public const string NetworkRestored = "NetworkRestored";
        public const string NetworkChanged = "NetworkChanged";
        public const string EngineStarted = "EngineStarted";
        public const string EngineStopped = "EngineStopped";
        public const string EngineExited = "EngineExited";
        public const string EngineUnresponsive = "EngineUnresponsive";
        public const string PermissionDenied = "PermissionDenied";
        public const string AdapterCreationFailed = "AdapterCreationFailed";
        public const string RouteConfigurationFailed = "RouteConfigurationFailed";
        public const string DnsConfigurationFailed = "DnsConfigurationFailed";
        public const string UserDisconnected = "UserDisconnected";
        public const string UserCancelled = "UserCancelled";
        public const string ApplicationStopped = "ApplicationStopped";
        public const string AuthenticationFailed = "AuthenticationFailed";
        public const string SubscriptionRequired = "SubscriptionRequired";
        public const string QuotaExceeded = "QuotaExceeded";
        public const string AccessRevoked = "AccessRevoked";
        public const string DiagnosticSnapshot = "DiagnosticSnapshot";
        public const string NonFatalError = "NonFatalError";

        public static readonly IReadOnlyList<string> All =
        [
            ApplicationStarted, ApplicationRecoveredAfterUnexpectedExit, ConnectionRequested, ServerSelectionStarted,
            ServerSelected, ServerSelectionFailed, ConfigurationRequested, ConfigurationReceived, ConfigurationFailed,
            ConnectionAttemptStarted, ConnectionAttemptFailed, ConnectionEstablished, ConnectionFailed,
            TunnelEstablished, TunnelUnresponsive, TunnelRecovered, ConnectionLost, ConnectionRestored,
            ReconnectStarted, ReconnectSucceeded, ReconnectFailed, FailoverStarted, FailoverSucceeded, FailoverFailed,
            AllServersFailed, NoEligibleServers, RecoveryBudgetExhausted, NetworkLost, NetworkRestored, NetworkChanged,
            EngineStarted, EngineStopped, EngineExited, EngineUnresponsive, PermissionDenied, AdapterCreationFailed,
            RouteConfigurationFailed, DnsConfigurationFailed, UserDisconnected, UserCancelled, ApplicationStopped,
            AuthenticationFailed, SubscriptionRequired, QuotaExceeded, AccessRevoked, DiagnosticSnapshot, NonFatalError
        ];

        /// <summary>The session reached a working tunnel.</summary>
        public static readonly IReadOnlySet<string> Established = new HashSet<string>(StringComparer.Ordinal)
            { ConnectionEstablished, TunnelEstablished };

        /// <summary>The session ended without a tunnel because of a transport / infrastructure problem.</summary>
        public static readonly IReadOnlySet<string> InfrastructureFailure = new HashSet<string>(StringComparer.Ordinal)
            { ConnectionFailed, AllServersFailed, NoEligibleServers, ServerSelectionFailed, ConfigurationFailed,
              RecoveryBudgetExhausted, EngineExited, EngineUnresponsive, AdapterCreationFailed, RouteConfigurationFailed,
              DnsConfigurationFailed };

        /// <summary>Access-policy outcomes: never counted as transport failures.</summary>
        public static readonly IReadOnlySet<string> PolicyRejection = new HashSet<string>(StringComparer.Ordinal)
            { AuthenticationFailed, SubscriptionRequired, QuotaExceeded, AccessRevoked, PermissionDenied };

        /// <summary>Expected endings: never counted as failures.</summary>
        public static readonly IReadOnlySet<string> ExpectedEnd = new HashSet<string>(StringComparer.Ordinal)
            { UserDisconnected, UserCancelled, ApplicationStopped };

        /// <summary>The tunnel was lost after it had been established.</summary>
        public static readonly IReadOnlySet<string> UnexpectedDisconnect = new HashSet<string>(StringComparer.Ordinal)
            { ConnectionLost, TunnelUnresponsive };
    }

    public static class Severities
    {
        public const string Debug = "Debug";
        public const string Info = "Info";
        public const string Warning = "Warning";
        public const string Error = "Error";
        public const string Critical = "Critical";
        public static readonly IReadOnlyList<string> All = [Debug, Info, Warning, Error, Critical];
    }

    public static class FailureStages
    {
        public const string Unknown = "Unknown";
        public const string Application = "Application";
        public const string Authentication = "Authentication";
        public const string Backend = "Backend";
        public const string ServerSelection = "ServerSelection";
        public const string ConfigurationDownload = "ConfigurationDownload";
        public const string DNS = "DNS";
        public const string TCP = "TCP";
        public const string UDP = "UDP";
        public const string TLS = "TLS";
        public const string WebSocket = "WebSocket";
        public const string VPNHandshake = "VPNHandshake";
        public const string Tunnel = "Tunnel";
        public const string Routing = "Routing";
        public const string Adapter = "Adapter";
        public const string Engine = "Engine";
        public const string HealthCheck = "HealthCheck";
        public const string Recovery = "Recovery";

        public static readonly IReadOnlyList<string> All =
        [
            Unknown, Application, Authentication, Backend, ServerSelection, ConfigurationDownload, DNS, TCP, UDP, TLS,
            WebSocket, VPNHandshake, Tunnel, Routing, Adapter, Engine, HealthCheck, Recovery
        ];
    }

    public static class FailureReasons
    {
        public const string Unknown = "Unknown";
        public const string NetworkUnavailable = "NetworkUnavailable";
        public const string NetworkChanged = "NetworkChanged";
        public const string DnsResolutionFailed = "DnsResolutionFailed";
        public const string TcpTimeout = "TcpTimeout";
        public const string ConnectionRefused = "ConnectionRefused";
        public const string ConnectionReset = "ConnectionReset";
        public const string TlsHandshakeFailed = "TlsHandshakeFailed";
        public const string WebSocketHandshakeFailed = "WebSocketHandshakeFailed";
        public const string VpnHandshakeTimeout = "VpnHandshakeTimeout";
        public const string TunnelUnresponsive = "TunnelUnresponsive";
        public const string EngineExited = "EngineExited";
        public const string BridgeDisconnected = "BridgeDisconnected";
        public const string AuthenticationFailed = "AuthenticationFailed";
        public const string CertificateRejected = "CertificateRejected";
        public const string PermissionDenied = "PermissionDenied";
        public const string AdapterCreationFailed = "AdapterCreationFailed";
        public const string RouteConfigurationFailed = "RouteConfigurationFailed";
        public const string DnsConfigurationFailed = "DnsConfigurationFailed";
        public const string ProcessTerminated = "ProcessTerminated";
        public const string BackendUnavailable = "BackendUnavailable";
        public const string ServerListUnavailable = "ServerListUnavailable";
        public const string ConfigurationDownloadFailed = "ConfigurationDownloadFailed";
        public const string NoEligibleServers = "NoEligibleServers";
        public const string QuotaExceeded = "QuotaExceeded";
        public const string SubscriptionRequired = "SubscriptionRequired";
        public const string AccessRevoked = "AccessRevoked";
        public const string UserCancelled = "UserCancelled";
        public const string ApplicationShutdown = "ApplicationShutdown";
        public const string AllServersFailed = "AllServersFailed";
        public const string RecoveryBudgetExhausted = "RecoveryBudgetExhausted";

        public static readonly IReadOnlyList<string> All =
        [
            Unknown, NetworkUnavailable, NetworkChanged, DnsResolutionFailed, TcpTimeout, ConnectionRefused,
            ConnectionReset, TlsHandshakeFailed, WebSocketHandshakeFailed, VpnHandshakeTimeout, TunnelUnresponsive,
            EngineExited, BridgeDisconnected, AuthenticationFailed, CertificateRejected, PermissionDenied,
            AdapterCreationFailed, RouteConfigurationFailed, DnsConfigurationFailed, ProcessTerminated,
            BackendUnavailable, ServerListUnavailable, ConfigurationDownloadFailed, NoEligibleServers, QuotaExceeded,
            SubscriptionRequired, AccessRevoked, UserCancelled, ApplicationShutdown, AllServersFailed,
            RecoveryBudgetExhausted
        ];

        /// <summary>Not infrastructure faults: excluded from transport failure rates.</summary>
        public static readonly IReadOnlySet<string> NonInfrastructure = new HashSet<string>(StringComparer.Ordinal)
            { UserCancelled, ApplicationShutdown, QuotaExceeded, SubscriptionRequired, AccessRevoked,
              AuthenticationFailed, PermissionDenied };
    }

    public static class Platforms
    {
        public const string Android = "Android";
        public const string Windows = "Windows";
        public const string MacOS = "macOS";
        public const string iOS = "iOS";
        public const string Linux = "Linux";
        public static readonly IReadOnlyList<string> All = [Android, Windows, MacOS, iOS, Linux];
    }

    public static class NetworkTypes
    {
        public const string Unknown = "Unknown";
        public const string WiFi = "WiFi";
        public const string Cellular = "Cellular";
        public const string Ethernet = "Ethernet";
        public const string Vpn = "VPN";
        public const string Other = "Other";
        public const string None = "None";
        public static readonly IReadOnlyList<string> All = [Unknown, WiFi, Cellular, Ethernet, Vpn, Other, None];
    }

    public static class Protocols
    {
        public const string OpenVpn = "OpenVPN";
        public const string Xray = "Xray";
        public const string Other = "Other";
    }

    public static class Transports
    {
        public const string Udp = "UDP";
        public const string Tcp = "TCP";
        public const string Wss = "WSS";
        public const string Other = "Other";
    }

    public static class SelectionModes
    {
        public const string Automatic = "Automatic";
        public const string Manual = "Manual";
        public const string Imported = "Imported";
    }

    public static class AttemptResults
    {
        public const string Succeeded = "Succeeded";
        public const string Failed = "Failed";
        public const string Cancelled = "Cancelled";
        public const string Skipped = "Skipped";
    }

    public static class IngestStatuses
    {
        public const string Accepted = "Accepted";
        public const string Duplicate = "Duplicate";
        public const string Rejected = "Rejected";
        public const string RetryLater = "RetryLater";
        public const string Disabled = "Disabled";
    }

    public static class RejectCodes
    {
        public const string UnsupportedSchemaVersion = "UnsupportedSchemaVersion";
        public const string InvalidReportId = "InvalidReportId";
        public const string InvalidField = "InvalidField";
        public const string MissingField = "MissingField";
        public const string InvalidTimestamp = "InvalidTimestamp";
        public const string TooOld = "TooOld";
        public const string TooLarge = "TooLarge";
        public const string TooManyTimelineEntries = "TooManyTimelineEntries";
        public const string SensitiveField = "SensitiveField";
        public const string DiagnosticsDisabled = "DiagnosticsDisabled";
        public const string PlatformDisabled = "PlatformDisabled";
        public const string ConnectionReportsDisabled = "ConnectionReportsDisabled";
        public const string FailureReportsDisabled = "FailureReportsDisabled";
        public const string StorageUnavailable = "StorageUnavailable";
        /// <summary>Status Duplicate only: another report with the same reportId but a different body was received in the same batch; the first one wins.</summary>
        public const string ConflictingPayload = "ConflictingPayload";
        /// <summary>Status Rejected only: an attempt could not be stored because of an unresolvable conflict (never expected in practice).</summary>
        public const string AttemptConflict = "AttemptConflict";
    }

    public static class AvailabilityCategories
    {
        public const string Unknown = "Unknown";
        public const string InsufficientData = "InsufficientData";
        public const string Healthy = "Healthy";
        public const string Degraded = "Degraded";
        public const string PossiblyUnavailable = "PossiblyUnavailable";
        public const string PossibleRegionalRestriction = "PossibleRegionalRestriction";
        public const string PossibleProviderRestriction = "PossibleProviderRestriction";
        public const string PossibleServerFailure = "PossibleServerFailure";
    }
}

/// <summary>Hard limits enforced by the backend. Policy values may be lower, never higher.</summary>
public static class ClientDiagnosticLimits
{
    public const int MaxBatchReports = 50;
    public const int MaxReportBytes = 32 * 1024;
    public const int MaxRequestBytes = 512 * 1024;
    public const int MaxTimelineEntries = 50;
    public const int MaxAttemptsPerReport = 20;
    public const int MaxJsonDepth = 8;
    public const int MaxIdentifierLength = 48;
    public const int MaxVersionLength = 32;
    public const int MaxOsVersionLength = 64;
    public const int MaxDeviceModelLength = 64;
    public const int MaxInstallationIdLength = 64;
    public const int MaxFutureSkewMinutes = 10;
    /// <summary>Upper bound of every retryAfterSeconds / Retry-After value the backend sends.</summary>
    public const int MaxRetryAfterSeconds = 3600;

    /// <summary>Regex for enum-like string values: letters, digits, '_', '-', '.', max 48 chars.</summary>
    public const string IdentifierPattern = "^[A-Za-z0-9_.\\-]{1,48}$";
}
