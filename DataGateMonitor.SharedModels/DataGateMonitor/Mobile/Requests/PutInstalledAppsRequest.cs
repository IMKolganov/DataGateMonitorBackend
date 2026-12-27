using System.ComponentModel.DataAnnotations;

namespace DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;

/// <summary>Full snapshot of the apps installed on one device; it replaces the previously stored one.</summary>
public class PutInstalledAppsRequest
{
    public const int MaxApps = 2000;

    [Required, MaxLength(128)]
    public string InstallationId { get; set; } = string.Empty;

    [Required, MaxLength(MaxApps)]
    public List<InstalledAppItem> Apps { get; set; } = [];
}

public class InstalledAppItem
{
    [Required, MaxLength(255)]
    public string PackageName { get; set; } = string.Empty;

    [MaxLength(256)]
    public string? Label { get; set; }

    public bool IsSystemApp { get; set; }
}
