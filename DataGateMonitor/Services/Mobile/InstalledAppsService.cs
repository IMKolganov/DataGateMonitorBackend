using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;

namespace DataGateMonitor.Services.Mobile;

public sealed class InstalledAppsService(
    IQueryService<DeviceInstalledApp, int> queryService,
    ICommandService<DeviceInstalledApp, int> commandService) : IInstalledAppsService
{
    public async Task<PutInstalledAppsResponse> ReplaceAsync(
        PutInstalledAppsRequest request, int userId, CancellationToken ct)
    {
        var installationId = request.InstallationId.Trim();
        var incoming = request.Apps
            .Where(a => !string.IsNullOrWhiteSpace(a?.PackageName))
            .GroupBy(a => a.PackageName.Trim(), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

        var stored = await queryService.Where(
            a => a.UserId == userId && a.InstallationId == installationId, ct: ct);

        var response = new PutInstalledAppsResponse { Total = incoming.Count };

        foreach (var app in stored)
        {
            if (!incoming.Remove(app.PackageName, out var item))
            {
                await commandService.Delete(app, saveChanges: false, ct);
                response.Removed++;
                continue;
            }

            if (app.Label == item.Label && app.IsSystemApp == item.IsSystemApp)
                continue;

            app.Label = item.Label;
            app.IsSystemApp = item.IsSystemApp;
            await commandService.Update(app, saveChanges: false, ct);
            response.Updated++;
        }

        var added = incoming.Select(pair => new DeviceInstalledApp
        {
            UserId = userId,
            InstallationId = installationId,
            PackageName = pair.Key,
            Label = pair.Value.Label,
            IsSystemApp = pair.Value.IsSystemApp,
        }).ToList();

        await commandService.AddRange(added, saveChanges: false, ct);
        response.Added = added.Count;

        // One SaveChanges, so the snapshot is replaced atomically.
        await commandService.SaveChanges(ct);

        return response;
    }
}
