using System.ComponentModel.DataAnnotations;

namespace DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;

/// <summary>The whole list of apps recommended to bypass the VPN; it replaces the stored one.</summary>
public class PutRecommendedBypassAppsRequest
{
    public const int MaxPackages = 500;

    [Required, MaxLength(MaxPackages)]
    public List<string> PackageNames { get; set; } = [];
}
