namespace DataGateMonitor.Models;

/// <summary>A message an administrator publishes for everyone using the client apps.</summary>
public class Announcement : BaseEntity<int>
{
    public string Title { get; set; } = default!;
    public string Message { get; set; } = default!;
    public int? CreatedByUserId { get; set; }
}
