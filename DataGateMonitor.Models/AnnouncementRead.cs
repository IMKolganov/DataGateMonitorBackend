namespace DataGateMonitor.Models;

/// <summary>A user has read an announcement. One row per (user, announcement); the first read time is kept.</summary>
public class AnnouncementRead : BaseEntity<int>
{
    public int UserId { get; set; }
    public int AnnouncementId { get; set; }

    /// <summary>UTC.</summary>
    public DateTimeOffset ReadAt { get; set; }
}
