using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.Services.Announcements;

public sealed class AnnouncementService(
    IQueryService<Announcement, int> query,
    ICommandService<Announcement, int> command,
    IQueryService<AnnouncementRead, int> readQuery,
    ICommandService<AnnouncementRead, int> readCommand
) : IAnnouncementService
{
    public async Task<GetAnnouncementsResponse> GetLatestAsync(int limit, int? userId, bool withReadCounts,
        CancellationToken ct)
    {
        var safeLimit = limit <= 0
            ? GetAnnouncementsRequest.DefaultLimit
            : Math.Min(limit, GetAnnouncementsRequest.MaxLimit);

        var page = await query.Page(
            1,
            safeLimit,
            orderBy: q => q.OrderByDescending(a => a.Id),
            ct: ct);

        var items = page.Items.Select(ToDto).ToList();

        if (userId is { } reader && items.Count > 0)
        {
            var ids = items.Select(i => i.Id).ToList();
            var read = (await readQuery.Where(r => r.UserId == reader && ids.Contains(r.AnnouncementId), ct: ct))
                .Select(r => r.AnnouncementId)
                .ToHashSet();
            foreach (var item in items)
                item.IsRead = read.Contains(item.Id);
        }

        if (withReadCounts && items.Count > 0)
        {
            var ids = items.Select(i => i.Id).ToList();
            var counts = await readQuery.Query()
                .Where(r => ids.Contains(r.AnnouncementId))
                .GroupBy(r => r.AnnouncementId)
                .Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count, ct);
            foreach (var item in items)
                item.ReadCount = counts.GetValueOrDefault(item.Id);
        }

        return new GetAnnouncementsResponse { Items = items };
    }

    public async Task MarkReadAsync(int userId, IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var requested = ids.Distinct().ToList();
        if (requested.Count == 0)
            return;

        for (var attempt = 1; ; attempt++)
        {
            var existing = (await query.Where(a => requested.Contains(a.Id), ct: ct)).Select(a => a.Id).ToList();
            var alreadyRead = (await readQuery.Where(r => r.UserId == userId && existing.Contains(r.AnnouncementId),
                    ct: ct))
                .Select(r => r.AnnouncementId)
                .ToHashSet();

            var now = DateTimeOffset.UtcNow;
            var added = existing.Where(id => !alreadyRead.Contains(id))
                .Select(id => new AnnouncementRead
                {
                    UserId = userId,
                    AnnouncementId = id,
                    ReadAt = now,
                    CreateDate = now,
                    LastUpdate = now
                })
                .ToList();

            try
            {
                await readCommand.AddRange(added, saveChanges: true, ct);
                return;
            }
            catch (DbUpdateException) when (attempt == 1)
            {
                // Another device of the same user got there first (or an announcement was just withdrawn):
                // drop the pending rows and insert only what is still missing.
                foreach (var row in added)
                    await readCommand.Delete(row, saveChanges: false, ct);
            }
        }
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
