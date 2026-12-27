using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;

namespace DataGateMonitor.Services.Mobile;

public sealed class RecommendedBypassAppsService(
    IQueryService<RecommendedBypassApp, int> queryService,
    ICommandService<RecommendedBypassApp, int> commandService) : IRecommendedBypassAppsService
{
    public async Task<RecommendedBypassAppsResponse> GetAsync(CancellationToken ct)
    {
        var stored = await queryService.GetAll(ct: ct);
        return ToResponse(stored.Select(a => a.PackageName));
    }

    public async Task<RecommendedBypassAppsResponse> ReplaceAsync(
        IEnumerable<string> packageNames, CancellationToken ct)
    {
        var incoming = packageNames
            .Select(p => p?.Trim() ?? string.Empty)
            .Where(p => p.Length > 0)
            .ToHashSet(StringComparer.Ordinal);

        if (incoming.Any(p => p.Length > 255))
            throw new InvalidOperationException("Package name is longer than 255 characters.");

        var added = new HashSet<string>(incoming, StringComparer.Ordinal);
        foreach (var app in await queryService.GetAll(ct: ct))
        {
            if (!added.Remove(app.PackageName))
                await commandService.Delete(app, saveChanges: false, ct);
        }

        await commandService.AddRange(
            added.Select(p => new RecommendedBypassApp { PackageName = p }).ToList(), saveChanges: false, ct);
        await commandService.SaveChanges(ct);

        return ToResponse(incoming);
    }

    private static RecommendedBypassAppsResponse ToResponse(IEnumerable<string> packageNames)
        => new() { PackageNames = packageNames.Order(StringComparer.Ordinal).ToList() };
}
