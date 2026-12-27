using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Paging;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.Services.Mobile;

public sealed class InstalledAppsReportService(
    IQueryService<DeviceInstalledApp, int> appQueryService,
    IQueryService<User, int> userQueryService) : IInstalledAppsReportService
{
    public async Task<InstalledAppsPageResponse> GetAppsAsync(GetInstalledAppsRequest request, CancellationToken ct)
    {
        var (page, pageSize) = Paging(request);
        var apps = Filter(request);

        var total = await apps.CountAsync(ct);
        var rows = await (
                from app in apps
                join user in userQueryService.Query() on app.UserId equals user.Id into users
                from user in users.DefaultIfEmpty()
                orderby app.UserId, app.InstallationId, app.PackageName
                select new InstalledAppRow
                {
                    Id = app.Id,
                    UserId = app.UserId,
                    UserName = user == null ? null : user.DisplayName,
                    UserEmail = user == null ? null : user.Email,
                    InstallationId = app.InstallationId,
                    PackageName = app.PackageName,
                    Label = app.Label,
                    IsSystemApp = app.IsSystemApp,
                    FirstSeen = app.CreateDate,
                })
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new InstalledAppsPageResponse
        {
            Apps = PagedResponseFactory.Create(rows, page, pageSize, total),
        };
    }

    public async Task<InstalledAppsSummaryResponse> GetSummaryAsync(
        GetInstalledAppsRequest request, CancellationToken ct)
    {
        var (page, pageSize) = Paging(request);
        var groups = Filter(request).GroupBy(a => a.PackageName);

        var total = await groups.CountAsync(ct);
        var rows = await groups
            .Select(g => new
            {
                PackageName = g.Key,
                // Devices can report different labels for one package (locale), any of them will do.
                Label = g.Max(a => a.Label),
                SystemRows = g.Count(a => a.IsSystemApp),
                UsersCount = g.Select(a => a.UserId).Distinct().Count(),
                DevicesCount = g.Select(a => a.InstallationId).Distinct().Count(),
            })
            .OrderByDescending(x => x.UsersCount)
            .ThenByDescending(x => x.DevicesCount)
            .ThenBy(x => x.PackageName)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = rows.Select(x => new InstalledAppSummary
        {
            PackageName = x.PackageName,
            Label = x.Label,
            IsSystemApp = x.SystemRows > 0,
            UsersCount = x.UsersCount,
            DevicesCount = x.DevicesCount,
        }).ToList();

        return new InstalledAppsSummaryResponse
        {
            Apps = PagedResponseFactory.Create(items, page, pageSize, total),
        };
    }

    private static (int Page, int PageSize) Paging(GetInstalledAppsRequest request) =>
        (Math.Max(1, request.Page), Math.Clamp(request.PageSize, 1, GetInstalledAppsRequest.MaxPageSize));

    private IQueryable<DeviceInstalledApp> Filter(GetInstalledAppsRequest request)
    {
        var apps = appQueryService.Query();

        if (!request.IncludeSystem)
            apps = apps.Where(a => !a.IsSystemApp);

        var packageName = request.PackageName?.Trim();
        if (!string.IsNullOrEmpty(packageName))
            apps = apps.Where(a => a.PackageName == packageName);

        var search = request.Search?.Trim().ToLower();
        if (!string.IsNullOrEmpty(search))
            apps = apps.Where(a => a.PackageName.ToLower().Contains(search)
                                   || (a.Label != null && a.Label.ToLower().Contains(search)));

        var user = request.User?.Trim().ToLower();
        if (!string.IsNullOrEmpty(user))
        {
            var userId = int.TryParse(user, out var parsed) ? parsed : (int?)null;
            var userIds = userQueryService.Query()
                .Where(u => u.Id == userId
                            || u.DisplayName.ToLower().Contains(user)
                            || (u.Email != null && u.Email.ToLower().Contains(user)))
                .Select(u => u.Id);
            apps = apps.Where(a => userIds.Contains(a.UserId));
        }

        return apps;
    }
}
