using System.ComponentModel.DataAnnotations;

namespace DataGateMonitor.Models;

public class RecommendedBypassApp : BaseEntity<int>
{
    [Required, MaxLength(255)]
    public string PackageName { get; set; } = null!;
}
