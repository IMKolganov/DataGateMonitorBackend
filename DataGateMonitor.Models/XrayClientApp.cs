namespace DataGateMonitor.Models;

/// <summary>
/// App that last downloaded an Xray client link. VLESS carries nothing like OpenVPN peer info,
/// so this is the only place the connecting app identifies itself.
/// <see cref="BaseEntity{TKey}.LastUpdate"/> is the time of that download.
/// </summary>
public class XrayClientApp : BaseEntity<int>
{
    public int VpnServerId { get; set; }
    public string CommonName { get; set; } = string.Empty;

    /// <summary>Null when the app sent no identity headers (an old build).</summary>
    public string? ClientName { get; set; }

    public string? ClientVersion { get; set; }
}
