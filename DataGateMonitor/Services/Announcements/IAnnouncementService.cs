using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;

namespace DataGateMonitor.Services.Announcements;

public interface IAnnouncementService
{
    /// <param name="userId">Whose read marks to report; <c>null</c> (service accounts) reports everything as unread.</param>
    Task<GetAnnouncementsResponse> GetLatestAsync(int limit, int? userId, bool withReadCounts, CancellationToken ct);

    /// <summary>Marks announcements as read. Unknown ids and already read ones are left as they are.</summary>
    Task MarkReadAsync(int userId, IReadOnlyCollection<int> ids, CancellationToken ct);

    Task<AnnouncementDto> CreateAsync(CreateAnnouncementRequest request, int? createdByUserId, CancellationToken ct);

    /// <returns><c>false</c> when there is no announcement with this id.</returns>
    Task<bool> DeleteAsync(int id, CancellationToken ct);
}
