namespace DataGateMonitor.SharedModels.DataGateMonitor.VpnServerClients.Dto;

/// <summary>VPN client application a user connected with, taken from connect events.</summary>
public sealed class ClientAppInfoDto
{
    /// <summary>Client identifier as reported by OpenVPN (<c>IV_GUI_VER</c> or <c>IV_VER</c>).</summary>
    public string Raw { get; set; } = string.Empty;

    /// <summary>True when the client is a DataGate app that is far behind <see cref="LatestVersion"/>.</summary>
    public bool IsOutdated { get; set; }

    /// <summary>Newest version of the same DataGate app recently seen; null for other clients.</summary>
    public string? LatestVersion { get; set; }

    /// <summary>UTC timestamp of the latest connect event with this client.</summary>
    public DateTimeOffset LastConnectedAtUtc { get; set; }
}
