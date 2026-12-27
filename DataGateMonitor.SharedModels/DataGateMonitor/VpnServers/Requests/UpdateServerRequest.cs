using System.ComponentModel.DataAnnotations;
using DataGateMonitor.SharedModels.Enums;

namespace DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Requests;

public class UpdateServerRequest
{
    public VpnServerType ServerType { get; set; }

    [Required]
    [Range(1, int.MaxValue)]
    public int Id { get; set; }

    [Required(ErrorMessage = "Server name is required.")]
    public string ServerName { get; set; } = string.Empty;

    public bool IsOnline { get; set; }

    public bool IsDefault { get; set; }

    public string ApiUrl { get; set; } = string.Empty;

    public double? Latitude { get; set; }

    public double? Longitude { get; set; }

    public bool IsEnableWss { get; set; } = true;

    public bool IsPiHoleEnabled { get; set; }

    /// <summary>When false, external availability probe skips this server.</summary>
    public bool IsAvailabilityCheckEnabled { get; set; } = true;

    public List<int> QuotaPlanIds { get; set; } = new();

    public List<int> TagIds { get; set; } = new();

    /// <summary>When true, background polling is disabled for this server.</summary>
    public bool IsDisabled { get; set; }

    /// <summary>Only dashboard admins see this server and may get profiles for it.</summary>
    public bool IsAdminOnly { get; set; }

    /// <summary>Service server: left out of all-server statistics; client data is shown to admins only.</summary>
    public bool IsExcludedFromStatistics { get; set; }

    /// <summary>
    /// Soft-delete flag. Set to hide the server from the default list; clear to restore it.
    /// </summary>
    public bool IsDeleted { get; set; }
}
