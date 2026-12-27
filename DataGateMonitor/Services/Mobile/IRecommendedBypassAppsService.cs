using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;

namespace DataGateMonitor.Services.Mobile;

public interface IRecommendedBypassAppsService
{
    Task<RecommendedBypassAppsResponse> GetAsync(CancellationToken ct);
    Task<RecommendedBypassAppsResponse> ReplaceAsync(IEnumerable<string> packageNames, CancellationToken ct);
}
