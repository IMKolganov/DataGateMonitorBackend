namespace DataGateMonitor.SharedModels.DataGateXRayManager.Info;

/// <summary>
/// How Xray actually runs on a node (non-secret). Built by the node from its env and the rendered
/// <c>config.json</c>; never carries private keys, certificates paths, short ids or client ids.
/// Null on <see cref="ConfigInfoResponse.Node"/> for nodes that predate this report.
/// </summary>
public class XrayNodeConfigResponse
{
    /// <summary><c>generated</c> (render-config.sh) | <c>external</c> (XRAY_EXTERNAL_CONFIG_PATH) | <c>unknown</c>.</summary>
    public string ConfigSource { get; set; } = "unknown";

    /// <summary>XRAY_TRANSPORT_MODE of the primary inbound: plain | tls | reality (<c>null</c> if unknown).</summary>
    public string? TransportMode { get; set; }

    /// <summary>xray-core version running on the node (e.g. <c>26.10.21</c>).</summary>
    public string? CoreVersion { get; set; }

    public bool AcceptProxyProtocol { get; set; }

    /// <summary>Inbound TCP keepalive; null when disabled or unknown.</summary>
    public int? TcpKeepAliveIdleSeconds { get; set; }

    public int? TcpKeepAliveIntervalSeconds { get; set; }

    public int? OnlineSessionStaleAfterSeconds { get; set; }

    /// <summary>XRAY_CLIENT_LINK_TRANSPORT as configured: primary | xhttp.</summary>
    public string? ClientLinkTransportConfigured { get; set; }

    /// <summary>Inbound that issued profiles really point at (xhttp is downgraded to primary when its inbound is absent).</summary>
    public string? ClientLinkTransportEffective { get; set; }

    public XrayXhttpInfo Xhttp { get; set; } = new();

    /// <summary>XRAY__DOMAIN — hostname used as TLS SNI in issued profiles.</summary>
    public string? Domain { get; set; }

    /// <summary>XRay:DefaultClientFlow (e.g. xtls-rprx-vision); empty when none.</summary>
    public string? ClientFlow { get; set; }

    public bool DnsIdentityEnabled { get; set; }

    public string? DnsIdentitySubnet { get; set; }

    public string? DnsIdentityInterface { get; set; }

    /// <summary>Count of blocklist routing rules (blackhole) in the rendered config; null when unknown.</summary>
    public int? BlocklistRuleCount { get; set; }

    /// <summary>Public client-facing inbounds of the rendered config (the internal API inbound is omitted).</summary>
    public List<XrayInboundInfo> Inbounds { get; set; } = [];

    /// <summary>Why the rendered config could not be inspected (the rest is then env-derived only).</summary>
    public string? ConfigReadError { get; set; }
}

public class XrayXhttpInfo
{
    /// <summary>XRAY_XHTTP_ENABLED requested.</summary>
    public bool Requested { get; set; }

    /// <summary>The xHTTP inbound really exists in the rendered config (it may be skipped or rolled back).</summary>
    public bool Present { get; set; }

    public string? Tag { get; set; }
    public int? Port { get; set; }
    public string? Path { get; set; }
    public string? Mode { get; set; }
    public string? Security { get; set; }
}

public class XrayInboundInfo
{
    public string? Tag { get; set; }
    public string? Protocol { get; set; }
    public int? Port { get; set; }

    /// <summary>streamSettings.network: tcp | xhttp | ws | grpc …</summary>
    public string? Network { get; set; }

    /// <summary>streamSettings.security: none | tls | reality.</summary>
    public string? Security { get; set; }

    public string? Path { get; set; }
    public string? Mode { get; set; }
    public List<string> Alpn { get; set; } = [];
    public List<string> ServerNames { get; set; } = [];
    public string? RealityDest { get; set; }
    public bool AcceptProxyProtocol { get; set; }
}
