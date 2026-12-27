using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;

namespace DataGateMonitor.Services.Announcements;

public sealed class AnnouncementService(
    IQueryService<Announcement, int> query,
    ICommandService<Announcement, int> command
) : IAnnouncementService
{
    public async Task<GetAnnouncementsResponse> GetLatestAsync(int limit, CancellationToken ct)
    {
        var safeLimit = limit <= 0
            ? GetAnnouncementsRequest.DefaultLimit
            : Math.Min(limit, GetAnnouncementsRequest.MaxLimit);

        var page = await query.Page(
            1,
            safeLimit,
            orderBy: q => q.OrderByDescending(a => a.Id),
            ct: ct);

        return new GetAnnouncementsResponse { Items = page.Items.Select(ToDto).ToList() };
    }

    public async Task<AnnouncementDto> CreateAsync(CreateAnnouncementRequest request, int? createdByUserId,
        CancellationToken ct)
    {
        var title = Require(request.Title, "Title", CreateAnnouncementRequest.MaxTitleLength);
        var message = Require(request.Message, "Message", CreateAnnouncementRequest.MaxMessageLength);

        var now = DateTimeOffset.UtcNow;
        var entity = await command.Add(new Announcement
        {
            Title = title,
            Message = message,
            CreatedByUserId = createdByUserId,
            CreateDate = now,
            LastUpdate = now
        }, saveChanges: true, ct);

        return ToDto(entity);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken ct)
    {
        var entity = await query.FindById(id, asNoTracking: false, ct: ct);
        if (entity == null)
            return false;

        await command.Delete(entity, saveChanges: true, ct);
        return true;
    }

    private static string Require(string? value, string field, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException($"{field} is required.");
        if (trimmed.Length > maxLength)
            throw new ArgumentException($"{field} must be at most {maxLength} characters.");
        return trimmed;
    }

    private static AnnouncementDto ToDto(Announcement a) => new()
    {
        Id = a.Id,
        Title = a.Title,
        Message = a.Message,
        CreatedAt = a.CreateDate
    };
}
