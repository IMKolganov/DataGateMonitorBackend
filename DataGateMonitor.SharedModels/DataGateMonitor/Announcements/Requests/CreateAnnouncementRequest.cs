namespace DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;

public sealed class CreateAnnouncementRequest
{
    public const int MaxTitleLength = 200;
    public const int MaxMessageLength = 4000;

    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
