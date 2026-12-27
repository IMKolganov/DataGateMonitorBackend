namespace DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;

public sealed class AnnouncementDto
{
    /// <summary>Grows with every new announcement, so clients can keep the last seen value to mark unread ones.</summary>
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Whether the signed-in user has marked this announcement as read.</summary>
    public bool IsRead { get; set; }
    /// <summary>How many users have read it. Filled for dashboard administrators only, otherwise <c>null</c>.</summary>
    public int? ReadCount { get; set; }
}
