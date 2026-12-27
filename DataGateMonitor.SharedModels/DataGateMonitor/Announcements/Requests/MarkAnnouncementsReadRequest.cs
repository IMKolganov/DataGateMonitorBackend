namespace DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;

public sealed class MarkAnnouncementsReadRequest
{
    public const int MaxIds = 100;

    public List<int> Ids { get; set; } = [];
}
