using System.ComponentModel.DataAnnotations;

namespace DataGateMonitor.Models;

public class DeviceInstalledApp : BaseEntity<int>
{
    [Required]
    public int UserId { get; set; }
    [Required, MaxLength(128)]
    public string InstallationId { get; set; } = null!;
    [Required, MaxLength(255)]
    public string PackageName { get; set; } = null!;
    [MaxLength(256)]
    public string? Label { get; set; }
    public bool IsSystemApp { get; set; }
}
