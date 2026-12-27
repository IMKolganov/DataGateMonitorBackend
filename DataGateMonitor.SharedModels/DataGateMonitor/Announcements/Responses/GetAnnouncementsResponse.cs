using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;

namespace DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses;

public sealed class GetAnnouncementsResponse
{
    /// <summary>Newest first.</summary>
    public List<AnnouncementDto> Items { get; set; } = [];
}
