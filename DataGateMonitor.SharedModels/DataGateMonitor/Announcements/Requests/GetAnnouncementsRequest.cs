namespace DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;

public sealed class GetAnnouncementsRequest
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;

    public int Limit { get; set; } = DefaultLimit;
}
