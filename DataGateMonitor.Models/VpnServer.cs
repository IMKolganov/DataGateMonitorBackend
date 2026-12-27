using DataGateMonitor.SharedModels.Enums;

namespace DataGateMonitor.Models;

public class VpnServer : BaseEntity<int>
{
    /// <summary>VPN/proxy stack (OpenVPN, Xray, …).</summary>
    public VpnServerType ServerType { get; set; } = VpnServerType.OpenVpn;

    public string ServerName { get; set; } = string.Empty;
    public bool IsOnline { get; set; } = false;

    /// <summary>
    /// Result of the external availability probe (status.rackot.ru-compatible).
    /// Written only by AvailabilityCheck — never by OpenVPN/Xray pollers (<see cref="IsOnline"/>).
    /// Default true so servers are not marked blocked before the first probe.
    /// </summary>
    public bool IsAvailableByExternalProbe { get; set; } = true;

    public DateTimeOffset? ExternalProbeCheckedAtUtc { get; set; }

    public string? ExternalProbeSummary { get; set; }

    /// <summary>
    /// When false, AvailabilityCheck skips this server and clears probe blocks.
    /// Default true. Distinct from the global AvailabilityCheck kill-switch in Settings.
    /// </summary>
    public bool IsAvailabilityCheckEnabled { get; set; } = true;

    /// <summary>Only dashboard admins see this server and may get profiles for it.</summary>
    public bool IsAdminOnly { get; set; }

    /// <summary>
    /// Service/technical server: left out of all-server statistics, and data about its clients is shown to admins only.
    /// </summary>
    public bool IsExcludedFromStatistics { get; set; }

    public bool IsDefault { get; set; } = false;
    public bool IsDisable { get; set; } = false;
    public string ApiUrl { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public bool IsEnableWss { get; set; } = true;
    public bool IsPiHoleEnabled { get; set; } = false;
    public bool IsDeleted { get; set; } = false;
    /// <summary>DCO (Data Channel Offload) enabled; from OpenVPN "status 3" GLOBAL_STATS dco_enabled. Not required in DB.</summary>
    public bool? DcoIsEnabled { get; set; }

    /// <summary>Last known OpenVPN/Xray manager assembly version from node <c>/api/info</c>.</summary>
    public string? ManagerVersion { get; set; }

    /// <summary>Last time the monitor polled the Xray node <c>GET /api/xray/clients</c> (any outcome).</summary>
    public DateTimeOffset? XrayClientsPolledAt { get; set; }

    /// <summary>Last error from Xray node client poll (HTTP failure or node-reported <c>PollError</c>).</summary>
    public string? XrayClientsPollError { get; set; }

    /// <summary>
    /// Last Xray runtime configuration reported by the node <c>/api/info</c> (JSON of
    /// <c>XrayNodeConfigResponse</c>; no secrets). Null for OpenVPN servers and nodes that do not report it.
    /// </summary>
    public string? XrayNodeConfigJson { get; set; }

    public DateTimeOffset? XrayNodeConfigUpdatedAt { get; set; }

    /// <summary>Optional UI folder for the servers list. Null = ungrouped.</summary>
    public int? VpnServerGroupId { get; set; }

    /// <summary>Order within the group (or among ungrouped servers when <see cref="VpnServerGroupId"/> is null).</summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// Trusted node event-signing key (SPKI PEM, ECDSA P-256). Bound on discovery approve, fetched from the node
    /// with the backend JWT, or trusted by an admin; authenticates node → backend local issuance events.
    /// </summary>
    public string? NodePublicKeyPem { get; set; }

    /// <summary>Hex SHA-256 of the key's SPKI DER — the key id nodes send in <c>X-DataGate-Node-Key</c>.</summary>
    public string? NodeKeyFingerprint { get; set; }

    /// <summary>Key announced by the node but not yet trusted (node unreachable for verification).</summary>
    public string? NodePendingPublicKeyPem { get; set; }

    public string? NodePendingKeyFingerprint { get; set; }
}