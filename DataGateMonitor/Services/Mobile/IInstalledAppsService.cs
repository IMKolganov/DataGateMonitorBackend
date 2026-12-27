using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;

namespace DataGateMonitor.Services.Mobile;

public interface IInstalledAppsService
{
    Task<PutInstalledAppsResponse> ReplaceAsync(PutInstalledAppsRequest request, int userId, CancellationToken ct);
}
