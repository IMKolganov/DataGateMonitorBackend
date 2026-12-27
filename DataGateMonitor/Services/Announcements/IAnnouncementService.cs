using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;

namespace DataGateMonitor.Services.Announcements;

public interface IAnnouncementService
{
    Task<GetAnnouncementsResponse> GetLatestAsync(int limit, CancellationToken ct);

    Task<AnnouncementDto> CreateAsync(CreateAnnouncementRequest request, int? createdByUserId, CancellationToken ct);

    /// <returns><c>false</c> when there is no announcement with this id.</returns>
    Task<bool> DeleteAsync(int id, CancellationToken ct);
}
