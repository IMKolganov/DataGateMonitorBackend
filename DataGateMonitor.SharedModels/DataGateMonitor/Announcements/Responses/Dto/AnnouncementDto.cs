namespace DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;

public sealed class AnnouncementDto
{
    /// <summary>Grows with every new announcement, so clients can keep the last seen value to mark unread ones.</summary>
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}
